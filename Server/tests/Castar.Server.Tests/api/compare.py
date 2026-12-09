import json,pathlib,sys
root=pathlib.Path(__file__).parent
a=root/sys.argv[1];b=root/sys.argv[2]
def api(path):
 rows=json.loads((path/'api.json').read_text(encoding='utf8'))
 # Pending classification order is intentionally unspecified and tied to random item IDs.
 for row in rows:
  if row.get('path','').startswith('/api/purchases/classification/pending'):
   for work in row['body']: work['items'].sort(key=lambda v:v['name'])
 return rows
errors=[]
for name,left,right in [('API',api(a),api(b)),('schema',json.loads((a/'schema.json').read_text(encoding='utf8')),json.loads((b/'schema.json').read_text(encoding='utf8'))),('financial',json.loads((a/'financial.json').read_text(encoding='utf8')),json.loads((b/'financial.json').read_text(encoding='utf8')))]:
 if left!=right: errors.append(name)
 print(name+': '+('MATCH' if left==right else 'DIFF'))
if errors: raise SystemExit('Differences: '+','.join(errors))
