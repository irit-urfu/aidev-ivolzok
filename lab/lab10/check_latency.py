import base64,collections,concurrent.futures,hashlib,json,math,os,secrets,socket,subprocess,threading,time,urllib.request,urllib.error,uuid
psql=os.environ.get("PSQL","psql")
def sql(s):
    return subprocess.run([psql,"-X","-qAt","-v","ON_ERROR_STOP=1","-h","127.0.0.1","-p","55439","-U","qa","-d","lab10final"],input=s,text=True,capture_output=True,check=True).stdout.strip()
if os.environ.get("ConnectionStrings__TripSplit") != "Host=127.0.0.1;Port=55439;Database=lab10final;Username=qa": raise SystemExit("Requires the isolated lab10final database on localhost:55439")
i=int(sql("select greatest(100000,coalesce(max(id),0)+10000) from expenses"))
tokens=[secrets.token_urlsafe(32) for _ in range(50)]
sessions=",".join("('%s',%d,'%s',now()+interval '20 minutes',now())"%(uuid.uuid4(),i+j,base64.b64encode(hashlib.sha256(t.encode()).digest()).decode()) for j,t in enumerate(tokens))
sql(f"""begin;
insert into users select {i}+j,'load'||({i}+j)||'@example.test','Guest'||j,now(),now() from generate_series(0,49) j;
insert into trips values({i},'QA','2026-12-01','2026-12-31','RUB','ACTIVE',now(),now());
insert into trip_members select {i},{i}+j,case when j=0 then 'OWNER' else 'MEMBER' end,'ACTIVE',now() from generate_series(0,49) j;
insert into expenses select {i}+j,{i},{i}+j%50,{i}+j%50,'QA','2026-12-14',50*(1+j%50),1,now(),now(),null from generate_series(0,999) j;
insert into expense_splits select {i}+j,{i}+k,1+j%50 from generate_series(0,999) j cross join generate_series(0,49) k;
insert into sessions values {sessions};commit;""")
proc=subprocess.Popen(["dotnet","server/TripSplit.Api/bin/Debug/net8.0/TripSplit.Api.dll","--urls","http://127.0.0.1:5080"],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
def sample(j,path,body=None):
    data=None if body is None else json.dumps(body).encode()
    h={"Cookie":"tripsplit_session="+tokens[j]+"; tripsplit_csrf=qa","X-CSRF-Token":"qa","Idempotency-Key":str(uuid.uuid4()),"Content-Type":"application/json"}
    req=urllib.request.Request("http://127.0.0.1:5080"+path,data=data,headers=h)
    start=time.perf_counter()
    try:
        with urllib.request.urlopen(req,timeout=60) as r:
            r.read();status=r.status
    except urllib.error.HTTPError as e: status=e.code
    return (time.perf_counter()-start)*1000,status
try:
    for _ in range(100):
        try: socket.create_connection(("127.0.0.1",5080),.1).close();break
        except OSError:time.sleep(.1)
    print("healthz",sample(0,"/healthz")[1])
    path="/api/trips/"+str(i)+"/"
    passed=True
    for name in ["feed?limit=50","debts","transfers","expenses"]:
        barrier=threading.Barrier(50)
        def run(j):
            body=None
            if name=="transfers":body={"receiver_id":i+(j+1)%50,"date":"2026-12-14","amount_cents":1}
            if name=="expenses":body={"payer_id":i+j,"participant_ids":[i+j],"title":"QA","date":"2026-12-14","amount_cents":1}
            barrier.wait()
            return [sample(j,path+name,body) for _ in range(3)]
        with concurrent.futures.ThreadPoolExecutor(50) as pool:
            rows=sum(pool.map(run,range(50)),[])
        times=sorted(t for t,s in rows)
        budget=(200,400) if name in ("debts","feed?limit=50") else (150,300)
        passed &= all(times[math.ceil(q*len(rows))-1] <= limit for q,limit in zip((.95,.99),budget)) and all(s == (200 if name in ("debts","feed?limit=50") else 201) for _,s in rows)
        print(name,len(rows),"p95",round(times[math.ceil(.95*len(rows))-1]),"p99",round(times[math.ceil(.99*len(rows))-1]),dict(collections.Counter(s for t,s in rows)),flush=True)
    if not passed: raise SystemExit("NFR-001 failed")
finally:proc.terminate();proc.wait()
