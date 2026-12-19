import asyncore,smtpd,threading,subprocess,time,socket,urllib.request,json,uuid,email,re
from http.cookies import SimpleCookie
import concurrent.futures,os
if os.environ.get("ConnectionStrings__TripSplit") != "Host=127.0.0.1;Port=55439;Database=lab10accept;Username=qa":
    raise SystemExit("Requires isolated lab10accept on localhost:55439")
messages=[]
class Mail(smtpd.SMTPServer):
    def process_message(self,peer,mailfrom,rcpttos,data,**kw):
        messages.append((rcpttos,email.message_from_bytes(data).get_payload(decode=True)))
smtp=Mail(("127.0.0.1",25080),None)
threading.Thread(target=asyncore.loop,daemon=True).start()
proc=subprocess.Popen(["dotnet","server/TripSplit.Api/bin/Debug/net8.0/TripSplit.Api.dll","--urls","http://127.0.0.1:5080"],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
def call(method,path,body=None,cookies=None,key=None):
    headers={"Content-Type":"application/json","Idempotency-Key":key or str(uuid.uuid4())}
    if cookies: headers.update({"Cookie":"; ".join(k+"="+v.value for k,v in cookies.items()),"X-CSRF-Token":cookies["tripsplit_csrf"].value})
    req=urllib.request.Request("http://127.0.0.1:5080/api/"+path,data=None if body is None else json.dumps(body).encode(),headers=headers,method=method)
    with urllib.request.urlopen(req,timeout=10) as r:
        jar=SimpleCookie()
        for value in r.headers.get_all("Set-Cookie",[]): jar.load(value)
        data=r.read()
        return json.loads(data) if data else None,jar
def login():
    addr=uuid.uuid4().hex+"@example.test"
    call("POST","auth/request-code",{"email":addr})
    code=re.search(rb"[0-9]{6}",next(text for tos,text in messages if addr in tos)).group().decode()
    user,jar=call("POST","auth/verify-code",{"email":addr,"code":code})
    return user["user"]["id"],jar
try:
    for _ in range(100):
        try: socket.create_connection(("127.0.0.1",5080),.2).close();break
        except OSError:time.sleep(.1)
    aid,a=login();bid,b=login()
    call("PUT","profile",{"display_name":"QA"},a)
    t,_=call("POST","trips",{"title":"Test","currency":"RUB","start_date":"2026-12-01","end_date":"2026-12-15"},a)
    path="trips/"+str(t["id"])
    inv,_=call("POST",path+"/invites",{},a)
    call("POST","invites/"+inv["invite_url"].split("/")[-1]+"/join",{},b)
    call("POST",path+"/expenses",{"title":"Lunch","date":"2026-12-02","amount_cents":200,"payer_id":aid,"participant_ids":[aid,bid]},a)
    assert call("GET",path+"/debts",cookies=b)[0]["personal_balance_cents"]==-100
    key=str(uuid.uuid4())
    barrier=threading.Barrier(8)
    def repeat(_):
        barrier.wait()
        return call("POST",path+"/transfers",{"receiver_id":aid,"amount_cents":100,"date":"2026-12-02"},b,key)[0]
    with concurrent.futures.ThreadPoolExecutor(8) as pool:
        copies=list(pool.map(repeat,range(8)))
    transfer=copies[0]
    assert all(c==transfer for c in copies)
    call("POST",path+"/transfers/"+str(transfer["id"])+"/decision",{"decision":"CONFIRMED","version":1},a)
    assert call("GET",path+"/debts",cookies=b)[0]["items"]==[]
    assert len(call("GET",path+"/feed",cookies=a)[0]["items"])==2
    call("POST",path+"/close",{},a)
    for _ in range(100):
        if len(messages)>=5:break
        time.sleep(.1)
    assert len(messages)>=5
    print("PASS: two SMTP logins, profile, trip, invite, expense, debts, transfer, confirmation, feed, close, three notifications")
finally:
    proc.terminate();proc.wait();smtp.close()

