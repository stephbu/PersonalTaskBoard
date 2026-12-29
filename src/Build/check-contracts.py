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
live_path=root/'docs/contracts/v3/mcp.json'
if live_path.exists():
    import hashlib
    live=json.loads(live_path.read_text())
    assert live['applicationContract']=='3' and live['endpoint']=='/mcp/v3'
    tools={t['name']:t for t in live['tools']}
    assert not any(name in tools for name in ('claim_recover','protected_override','settings','snapshots','card_move'))
    for name in ('card_tags','card_rank','claim_finish','claim_renew','claim_release','card_create','card_edit','session_resume','session_end','claim_next'):
        assert 'sessionHandle' in tools[name]['inputSchema']['required'],name
    finish=tools['claim_finish']['inputSchema']
    assert 'expectedContentRevision' in finish['required']
    assert not any(name in finish['properties'] for name in ('expectedLeaseRevision','expectedMetadataRevision','expectedColumnOrderRevision'))
    digest=hashlib.sha256(json.dumps(live,sort_keys=True,ensure_ascii=False,separators=(',',':')).encode()).hexdigest()
    assert ('SchemaSha256 = "'+digest+'"') in (root/'src/Kanban.Server/ContractManifest.cs').read_text()
    print('PASS live v3 tool allowlist, required handles and embedded schema digest')

# The human browser surface is separate from the frozen worker draft and MCP.
human=json.loads((root/'docs/contracts/human-v2.openapi.json').read_text())
assert human['openapi']=='3.1.0'
assert human['security']==[{'SessionCookie':[]}]
schemes=human['components']['securitySchemes']
for key,location,name in [('SessionCookie','cookie','__Host-Kanban'),
                          ('CsrfCookie','cookie','__Host-Kanban-CSRF'),
                          ('CsrfHeader','header','X-CSRF-TOKEN')]:
    assert schemes[key]=={'type':'apiKey','in':location,'name':name},key

def check_refs(value):
    if isinstance(value,list):
        for item in value: check_refs(item)
    elif isinstance(value,dict):
        if '$ref' in value:
            target=human
            assert value['$ref'].startswith('#/')
            for key in value['$ref'][2:].split('/'): target=target[key]
        for item in value.values(): check_refs(item)

check_refs(human)
schemas=human['components']['schemas']
for path,methods in human['paths'].items():
    assert path.startswith('/api/v2/'),path
    for method,op in methods.items():
        assert '200' in op['responses'] and '401' in op['responses'],path
        if method=='get':
            assert 'security' not in op,path
            continue
        assert method=='post' and op['security']==[{'SessionCookie':[],'CsrfCookie':[],'CsrfHeader':[]}],path

reads={
    'admin/boards/{id}/invitations':'PendingInvitations',
    'admin/oauth-clients/{id}':'OAuthClient',
    'admin/confidential-clients':'ConfidentialClientPage', 'admin/credentials':'CredentialPage',
    'admin/accounts':'AccountPage', 'admin/agents':'AgentPage',
    'agents':'OwnedClientPage', 'agent-boards':'AgentBoardPage',
    'admin/boards/{id}/members':'MemberPage',
    'admin/boards/{id}/deleted-cards':'DeletedCardPage',
    'session':'Session', 'boards':'BoardPage', 'boards/{id}/columns':'Columns',
    'boards/{id}/states':'Settings', 'boards/{id}/search':'SearchPage',
    'admin/behavior':'BehaviorSettings', 'boards/{id}/behavior':'BehaviorSettings',
    'columns/{id}':'Column', 'columns/{id}/cards':'ColumnPage',
    'cards/{id}':'Card', 'cards/{id}/activity':'Activity', 'cards/{id}/history':'HistoryPage',
}
board_writes={
    'setup':('SetupBoard',()),
    'boards':('CreateBoard',()),
    'boards/rename':('RenameBoard',('expectedAdministration',)),
    'states':('CreateState',('expectedAdministration',)),
    'states/reorder':('ReorderState',('expectedAdministration',)),
    'states/add':('AddStates',('expectedAdministration',)),
    'states/rename':('RenameState',('expectedAdministration',)),
    'states/remove':('RemoveState',('expectedAdministration','expectedSourceOrder','expectedDestinationOrder')),
}
# Administration revisions travel in the JSON body for these endpoints.
admin_commands={
    'admin/agents':('RegisterAgent','AgentResult'),
    'admin/agents/status':('SetAgentStatus','AgentResult'),
    'admin/oauth-clients':('RegisterClient','RegisterClientResult'),
    'admin/oauth-clients/provision':('ProvisionClient','ProvisionClientResult'),
    'admin/oauth-clients/status':('SetClientStatus','ClientResult'),
    'admin/oauth-clients/delete':('DeleteClient','DeleteClientResult'),
    'agents/access':('SetPrivateAgentAccess','PrivateAgentAccessResult'),
    'admin/credentials/rotate':('RotateCredential','RotateCredentialResult'),
    'admin/credentials/revoke':('RevokeCredential','RevokeCredentialResult'),
    'admin/delegations/revoke':('RevokeDelegation','RevokeDelegationResult'),
}
creates={'RegisterAgent','RegisterClient','ProvisionClient'}
invitation_commands={
    'admin/invitations':('InviteMember','InviteResult',()),
    'admin/invitations/cancel':('CancelInvitation','CancelInvitationResult',('expectedAdministration',)),
    'invitations/preview':('PreviewInvitation','InvitationPreview',()),
    'invitations/accept':('AcceptInvitation','GrantResult',()),
}
writes={
    **{path:(command,revisions) for path,(command,_,revisions) in invitation_commands.items()},
    **{path:(command,() if command in creates else ('expectedAdministration',))
       for path,(command,_) in admin_commands.items()},
    **board_writes,
    'admin/accounts/status':('SetHumanStatus',('expectedAdministration',)),
    'admin/members/remove':('RemoveMember',('expectedAdministration',)),
    'behavior':('SetBehavior',('expectedAdministration',)),
    'grants':('GrantBoard',()),
    'operation-contexts':('ContextRequest',()),
    'admin/claims/{claimId}/recover':('RecoverClaim',()),
    'cards':('CreateCard',()),
    'admin/cards/delete':('DeleteCard',('expectedContent','expectedMetadata','expectedOrder')),
    'admin/cards/restore':('RestoreCard',('expectedContent','expectedMetadata','expectedOrder')),
    'cards/edit':('EditCard',('expectedContent',)),
    'cards/tags':('TagCard',('expectedMetadata',)),
    'cards/rank':('RankCard',('expectedMetadata','expectedOrder')),
    'cards/move':('MoveCard',('expectedContent','expectedSourceOrder','expectedDestinationOrder')),
}

def schema_name(body):
    ref=body['content']['application/json']['schema']['$ref']
    assert ref.startswith('#/components/schemas/'),ref
    return ref.split('/')[-1]

# A GET and POST can share a path. Check operations individually.
documented={(method,path) for path,methods in human['paths'].items() for method in methods}
covered={(method,'/api/v2/'+route) for method,table in [('get',reads),('post',writes)] for route in table}
assert documented==covered,documented^covered
for entry in ('ConfidentialClient','Credential'):
    assert schemas[entry+'Page']['properties']['entries']['items']['$ref']=='#/components/schemas/'+entry
    assert not {'secret','secretHash','issuedCredential'} & set(schemas[entry]['properties'])
assert schemas['AgentPage']['properties']['entries']['items']['$ref']=='#/components/schemas/Agent'
assert set(schemas['Agent']['properties'])=={'id','name','enabled','administration'}
board_data=schemas['BoardResult']['properties']['data']
assert 'board' in board_data['required']
assert board_data['properties']['board']['$ref']=='#/components/schemas/Board'
assert board_data['properties']['columns']['items']['$ref']=='#/components/schemas/Column'
assert schemas['AddStates']['properties']['names']['items']['type']=='string'
assert {'boardId','columnId','destinationId'}<=set(schemas['RemoveState']['required'])
for route,result in reads.items():
    op=human['paths']['/api/v2/'+route]['get']
    assert schema_name(op['responses']['200'])==result,route
for route,(command,revisions) in writes.items():
    op=human['paths']['/api/v2/'+route]['post']
    body=op['requestBody']
    assert body['required'] and schema_name(body)==command,route
    result='OperationContext' if command=='ContextRequest' else 'CardResult'
    if route in invitation_commands:
        result=invitation_commands[route][1]
        if command=='InviteMember':
            assert schemas[command]['properties']['role']['default']==1
        if command in {'PreviewInvitation','AcceptInvitation'}:
            assert schemas[command]['properties']['token']['writeOnly']
            assert 'email' not in schemas[command]['properties']
    if route in admin_commands:
        result=admin_commands[route][1]
        schema=schemas[command]
        defaults={key for key,value in schema['properties'].items() if value.get('default') is False}
        optional={'additionalBoards','claimSources','moveDestinations'} if command=='ProvisionClient' else set()
        assert set(schema['properties'])-defaults-optional==set(schema['required']),route
        if revisions: assert {'412','428'}<=set(op['responses']),route
        data=schemas[result]['properties']['data']
        assert 'security' in data['required'],route
        if command in {'SetAgentStatus','SetClientStatus'}:
            assert defaults=={'enabled'},route
        if command in {'ProvisionClient','RegisterClient'}:
            assert defaults==({'confidential','preauthorized'} if command=='ProvisionClient' else set()),route
            if command=='ProvisionClient':
                assert schema['then']['properties']['redirects']['minItems']==1 and schema['then']['properties']['preauthorized']['const'] is True,route
            else:
                assert schema['properties']['confidential']['const'] is True,route
    if route=='admin/accounts/status':
        result='SetHumanStatusResult'
        assert 'enabled' in schemas[command]['required']
    if route=='admin/members/remove':
        result='RemoveMemberResult'
        assert {'412','428'}<=set(op['responses'])
    if route=='behavior':
        result='BehaviorResult'
        assert {'412','428'}<=set(op['responses'])
    if route=='grants':
        result='GrantResult'
        assert {'412','428'}<=set(op['responses'])
        assert schemas['GrantBoard']['properties']['role']['enum']==[1,2]
        assert 'expectedAdministration' not in schemas['GrantBoard']['required']
        assert schemas['Grant']['properties']['administrationIfMatch']['readOnly']
        assert any(p['name']=='If-Match' and not p['required'] for p in op['parameters'])
    if route in board_writes:
        result='BoardResult'
        assert set(schemas[command]['properties'])==set(schemas[command]['required']),route
        if revisions:
            assert {'412','428'}<=set(op['responses']),route
            assert any(p['in']=='header' and p['name']=='If-Match' and not p['required'] for p in op['parameters']),route
            resource='Column' if route=='states/rename' else 'Board'
            assert schemas[resource]['properties']['administrationIfMatch']['readOnly'],route
    assert schema_name(op['responses']['200'])==result,route
    if command in ('MoveCard','EditCard','TagCard','RankCard'):
        assert any(p['in']=='header' and p['name']=='If-Match' and not p['required'] for p in op['parameters'])
        field='metadataIfMatch' if command in ('TagCard','RankCard') else 'contentIfMatch'
        assert schemas['Card']['properties'][field]['readOnly']
    if command in ('RecoverClaim','DeleteCard','RestoreCard'):
        assert any(p['in']=='header' and p['name']=='If-Match' and p['required'] for p in op['parameters'])
        if command=='RecoverClaim': assert 'reason' in schemas[command]['required']
    if command not in ('ContextRequest','PreviewInvitation'):
        assert {'operationContext','operationNonce',*revisions}<=set(schemas[command]['required']),route
        for field in revisions:
            assert schemas[command]['properties'][field]['$ref']=='#/components/schemas/Revision',field
print('PASS human HTTP routes, request and response schemas, session, CSRF and board/state/card/grant revision predicates')


assert schemas['ProvisionClient']['properties']['role']['enum']==[1,2]
for schema in ('ProvisionClient','ProvisionBoard'):
    for capability in ('claimSources','moveDestinations'):
        assert {'$ref':'#/components/schemas/ColumnSelection'} in schemas[schema]['properties'][capability]['anyOf']
assert 'secret' not in schemas['OAuthClient']['properties']
assert 'secret' not in schemas['Credential']['properties']
print('PASS human OAuth administration request and response contracts')
