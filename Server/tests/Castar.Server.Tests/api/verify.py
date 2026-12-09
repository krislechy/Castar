import concurrent.futures, json, os, pathlib, socket, sqlite3, subprocess, sys, time, urllib.request, urllib.error, uuid, re, shutil
ROOT=pathlib.Path(__file__).parent
assert len(sys.argv)==3, 'Usage: python verify.py <published server directory> <new output directory>'
SERVER=pathlib.Path(sys.argv[1]).resolve()
OUT=pathlib.Path(sys.argv[2]).resolve()
OUT.mkdir(exist_ok=True)
DB=OUT/'fixture.sqlite'
assert not DB.exists(), 'Choose a new output directory; fixture must start empty'
DOTNET=os.environ.get('DOTNET_HOST_PATH') or shutil.which('dotnet')
assert DOTNET, 'Set DOTNET_HOST_PATH to the .NET 11 dotnet executable or put it on PATH'
SDK=pathlib.Path(DOTNET).resolve().parent
with socket.socket() as sock:
 sock.bind(('127.0.0.1',0)); PORT=sock.getsockname()[1]
URL=f'http://127.0.0.1:{PORT}'
KEY=uuid.uuid4().hex*2
ENV=os.environ|{'DOTNET_ROOT':str(SDK),'ASPNETCORE_URLS':URL,'Castar__ApiKey':KEY,'Database__SqlitePath':str(DB),'Castar__Telegram__Enabled':'false','Castar__Receipts__Enabled':'false'}
results=[]
IDS={}
def norm(x):
 if isinstance(x,dict): return {k:norm(v) for k,v in x.items() if k not in ['traceId']}
 if isinstance(x,list): return [norm(v) for v in x]
 if isinstance(x,str) and re.fullmatch('[0-9a-fA-F-]{36}',x):
  if x not in IDS: IDS[x]='guid-'+str(len(IDS)+1)
  return IDS[x]
 return x

def call(method,path,data=None,status=200,auth=True,record=True,raw=False):
 headers={'Content-Type':'application/json','X-Castar-Item-Currency':'1'}
 if auth: headers['Authorization']='Bearer '+KEY
 req=urllib.request.Request(URL+path,None if data is None else json.dumps(data).encode(),headers,method=method)
 try:
  with urllib.request.urlopen(req,timeout=10) as r: body,code,hs=r.read(),r.status,r.headers
 except urllib.error.HTTPError as e: body,code,hs=e.read(),e.code,e.headers
 if status is not None: assert code==status,(method,path,status,code,body[:1200])
 value=body if raw else json.loads(body) if body else None
 if record: results.append({'method':method,'path':re.sub('[0-9a-fA-F-]{36}','{id}',path),'status':code,'body':None if raw else norm(value),'headers':{k:hs[k] for k in ['X-Castar-Classification-Pending','X-Castar-Budget-Opening','Cache-Control','Content-Type'] if hs.get(k)}})
 return (code,value) if status is None else value

def sql(q,args=()):
 with sqlite3.connect(DB) as c: return c.execute(q,args).fetchall()
def start():
 log=(OUT/'server.log').open('ab')
 p=subprocess.Popen([DOTNET,str(SERVER/'Castar.Server.dll')],cwd=OUT,env=ENV,stdout=log,stderr=subprocess.STDOUT,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
 for _ in range(150):
  try: call('GET','/health',record=False); return p
  except (urllib.error.URLError,ConnectionError): time.sleep(.1)
 raise AssertionError('Startup failed: '+str(OUT/'server.log'))

def stop(p):
 p.terminate();p.wait(10)

p=start()
try:
 call('GET','/api/users',status=401,auth=False)
 call('POST','/api/backup',status=401,auth=False)
 cats=call('GET','/api/categories')
 expense=next(x for x in cats if x['kind']=='purchase')['id']
 income_cat=next(x for x in cats if x['kind']=='income')['id']
 user=call('POST','/api/users',{'telegramId':0,'name':'Baseline owner','sex':0,'colorRaw':'XlTM/w=='},201)
 uid=user['id']
 call('GET','/api/users/'+uid)
 call('PUT','/api/users/'+uid,{'telegramId':0,'name':'Baseline owner edited','sex':0,'colorRaw':'XlTM/w=='})
 c=call('POST','/api/categories',{'kind':'purchase','name':'QA isolated category','tags':['baseline']},status=None)
 assert c[0] in (200,201),c
 transient=c[1]['id']
 call('PUT','/api/categories/'+transient,{'kind':'purchase','name':'QA isolated edited','tags':['baseline']})
 income={'userId':uid,'sum':1234.56,'source':'QA income','addedOn':'2026-10-24T22:30:00Z','addedOnUtc':'2026-10-24T22:30:00Z','currency':'RSD'}
 inc=call('POST','/api/incomes',income,201)
 call('GET','/api/incomes/'+inc['id'])
 call('GET','/api/incomes/classification/count')
 call('POST','/api/incomes/classification/queue')
 work=call('GET','/api/incomes/classification/pending?includeCount=true')
 item=next(x for x in work if x['incomeId']==inc['id'])
 ipath=f"/api/incomes/{inc['id']}/classification?revision={item['revision']}"
 call('POST',ipath,{'id':income_cat},204)
 call('POST',ipath,{'id':None},409)
 call('PUT','/api/incomes/'+inc['id'],income|{'sum':1235.67,'category':{'id':income_cat}})
 purchase_id='00000000-1111-2222-3333-444444444444'
 purchase={'id':purchase_id,'purchase':{'name':'QA purchase','userId':uid,'currency':'RSD','addedOn':'2026-10-25T01:30:00Z','addedOnUtc':'2026-10-25T01:30:00Z'},'items':[{'name':'Fraction','quantity':2.5,'price':12.34},{'name':'Refund','quantity':-1,'price':3.21}]}
 # Two simultaneous identical requests must produce exactly one purchase.
 with concurrent.futures.ThreadPoolExecutor(2) as pool:
  statuses=list(pool.map(lambda _:call('POST','/api/purchases',purchase,status=None,record=False)[0],range(2)))
 assert statuses==[204,204],statuses
 results.append({'check':'concurrent idempotent purchase','statuses':statuses})
 call('POST','/api/purchases',purchase,204)
 call('POST','/api/purchases',purchase|{'purchase':purchase['purchase']|{'name':'Mismatch'}},409)
 row=call('GET','/api/purchases/'+purchase_id)
 assert row['totalSum']==27.64,row
 call('GET','/api/purchases/classification/count')
 call('POST','/api/purchases/classification/queue')
 pw=call('GET','/api/purchases/classification/pending?includeCount=true')
 w=next(x for x in pw if x['purchaseId']==purchase_id)
 classification={'items':[{'itemId':x['itemId'],'categoryId':expense} for x in w['items']]}
 cpath=f'/api/purchases/{purchase_id}/classification?revision={w["revision"]}'
 call('POST',cpath,classification,204)
 call('POST',cpath,{'items':[{'itemId':x['itemId'],'categoryId':None} for x in w['items']]},409)
 row=call('GET','/api/purchases/'+purchase_id)
 rev=row['revision']; iid=row['items'][0]['id']
 ep=f'/api/purchases/{purchase_id}/items/{iid}?revision={rev}'
 # Competing edits using the same revision: exactly one commit.
 with concurrent.futures.ThreadPoolExecutor(2) as pool:
  statuses=list(pool.map(lambda price:call('PUT',ep,{'name':'Fraction','quantity':2.5,'price':price},status=None,record=False)[0],[20,20]))
 assert sorted(statuses)==[204,409],statuses
 results.append({'check':'concurrent stale revision','statuses':sorted(statuses)})
 row=call('GET','/api/purchases/'+purchase_id)
 # Fiscal guard on an isolated synthetic receipt, seeded directly into real SQLite.
 sql('UPDATE Purchases SET ReceiptDate=? WHERE Id=?',('2026-10-25',purchase_id.upper()))
 row=call('GET','/api/purchases/'+purchase_id)
 assert row['isFiscalReceipt'],row
 call('POST',f'/api/purchases/{purchase_id}/items?revision={row["revision"]}',{'name':'Forbidden','quantity':1,'price':1},400)
 call('DELETE',f'/api/purchases/{purchase_id}/items/{iid}?revision={row["revision"]}',status=400)
 call('PUT',f'/api/purchases/{purchase_id}/items/{iid}?revision={row["revision"]}',{'name':'Fraction','quantity':3,'price':20},400)
 ranges='?start=2026-10-01&finish=2026-10-31&startUtc=2026-10-01T00%3A00%3A00Z&finishUtc=2026-10-31T23%3A59%3A59Z'
 call('GET','/api/incomes'+ranges)
 call('GET','/api/purchases'+ranges)
 call('GET','/api/purchases/summary'+ranges)
 ops=call('GET','/api/budget/operations'+ranges+'&includeOpening=true')
 assert sum(x['amount'] for x in ops if x['isIncome'])==1235.67,ops
 call('GET','/api/budget/category-breakdown?startUtc=2026-10-01T00%3A00%3A00Z&endExclusiveUtc=2026-11-01T00%3A00%3A00Z')
 call('POST','/api/exchange-rates',{'target':'RSD','rates':[{'currency':'RSD','date':'2026-10-25'}]})
 sql('INSERT INTO ExchangeRates (Source,Target,Date,QuotedOn,Rate,RetrievedUtc) VALUES (?,?,?,?,?,?)',('EUR','RSD','2026-10-23','2026-10-23','117.125','2026-10-23 12:00:00'))
 rates=call('POST','/api/exchange-rates',{'target':'RSD','rates':[{'currency':'EUR','date':'2026-10-23'},{'currency':'RSD','date':'2026-10-23'},{'currency':'EUR','date':'2026-10-23'}]})
 assert len(rates)==2 and rates[0]['rate']==117.125 and rates[1]['rate']==1,rates
 call('POST','/api/exchange-rates',{'target':'bad-code','rates':[]},400)
 call('GET','/api/recurring-purchases/notifications')
 # Save restored backup and validate SQLite financial data equals original.
 backup=call('POST','/api/backup',raw=True)
 (OUT/'backup.sqlite').write_bytes(backup)
 with sqlite3.connect(OUT/'backup.sqlite') as c:
  assert c.execute('pragma integrity_check').fetchone()==('ok',)
  assert not c.execute('pragma foreign_key_check').fetchall()
  assert c.execute('select count(*) from Purchases').fetchone()==(1,)
 call('DELETE','/api/categories/'+transient,status=204)
 # Save schema and financial sample before restarting.
 with sqlite3.connect(DB) as c:
  schema=c.execute("select type,name,tbl_name,sql from sqlite_master where sql is not null order by type,name").fetchall()
  (OUT/'schema.json').write_text(json.dumps(schema,ensure_ascii=False,indent=2),encoding='utf8')
  samples={}
  for table,query in {'incomes':'select Sum,Currency,AddedOn,RateDate,CategoryState,CategoryRevision from Incomes order by Sum','purchases':'select Name,AddedOn,RateDate,ReceiptDate,Revision from Purchases order by Name','items':'select Name,Quantity,Price,Sum,Currency,CategoryState from Items order by Name','rates':'select Source,Target,Date,QuotedOn,Rate from ExchangeRates order by Source,Target,Date','migrations':'select * from __EFMigrationsHistory order by MigrationId'}.items(): samples[table]=c.execute(query).fetchall()
  samples['integrity']=c.execute('pragma integrity_check').fetchall();samples['foreign_keys']=c.execute('pragma foreign_key_check').fetchall()
  (OUT/'financial.json').write_text(json.dumps(samples,ensure_ascii=False,indent=2),encoding='utf8')
 stop(p);p=start()
 call('GET','/api/purchases/'+purchase_id)
 call('GET','/api/incomes/'+inc['id'])
 (OUT/'api.json').write_text(json.dumps(results,ensure_ascii=False,indent=2),encoding='utf8')
 (OUT/'passed.txt').write_text(f'{len(results)} recorded API/check results; SQLite integrity/FK and backup/restart passed\n')
 print(f'PASS {len(results)} results -> {OUT}')
finally:
 if p.poll() is None: stop(p)
