"""CI-only differential test: local Python and local Rust, no public rooms."""
import json
import subprocess
import sys
import time
import urllib.request
from urllib.error import URLError, HTTPError
from pathlib import Path
import hashlib

sys.path.insert(0,str(Path(__file__).resolve().parents[2]/"order-room"))
from server import Rooms, canonical
VERSION={"protocol":2,"engineVersion":"7.0","physicsVersion":"7.0"}
def http(path,body=None,token=None):
    headers={"Content-Type":"application/json"}
    if token: headers["Authorization"]="Bearer "+token
    req=urllib.request.Request("http://127.0.0.1:8080"+path, data=None if body is None else json.dumps(body).encode(),headers=headers)
    with urllib.request.urlopen(req,timeout=4) as r: return json.load(r)
def scene(side):
    return json.dumps({"version":1,"title":"Сценарий","engineVersion":"7.0","physicsVersion":"7.0","tick":0,"hasLoopRegion":False,"rows":[{"identity":[side,0],"cards":[{"kind":"CreateCube","modifier":"None","parameters":[1e-7,-0.0,10000.0,0.0001]}]}]},ensure_ascii=False)
def normalized(s):
    return {k:v for k,v in s.items() if k not in {"code","serverTimeUnixMs","deadlineUnixMs"}}
def main(binary):
    proc=subprocess.Popen([binary],stdout=subprocess.DEVNULL,stderr=subprocess.PIPE)
    try:
        for i in range(80):
            if proc.poll() is not None: raise RuntimeError(proc.stderr.read().decode())
            try:
                assert http("/healthz")=={"ok":True,"protocol":2};break
            except URLError: time.sleep(.1)
        else: raise RuntimeError("local Rust candidate did not start")
        oracle=Rooms(clock=lambda:1000)
        pa=oracle.create(VERSION);ra=http("/v1/rooms",VERSION)
        pc=pa["state"]["code"];rc=ra["state"]["code"]
        path="/v1/rooms/"+rc
        assert normalized(pa["state"])==normalized(ra["state"])
        pb=oracle.join(pc,VERSION);rb=http(path+"/join",VERSION)
        assert normalized(pb["state"])==normalized(rb["state"])
        for po,ro,side in [(pb,rb,1),(pa,ra,-1)]:
            data={"revision":2,"scenario":scene(side)}
            ps=oracle.submit(pc,po["token"],data);rs=http(path+"/turn",data,ro["token"])
            assert normalized(ps)==normalized(rs),(normalized(ps),normalized(rs))
            assert normalized(oracle.submit(pc,po["token"],data))==normalized(http(path+"/turn",data,ro["token"]))
        assert rs["blue"]==canonical(json.loads(scene(-1)))
        assert rs["amber"]==canonical(json.loads(scene(1)))
        assert rs["transcriptHash"]==hashlib.sha256((rs["blue"]+"\n"+rs["amber"]).encode()).hexdigest()
        result={"transcriptHash":rs["transcriptHash"],"verdict":"LeftWins"}
        for po,ro in [(pa,ra),(pb,rb)]:
            assert normalized(oracle.result(pc,po["token"],result))==normalized(http(path+"/result",result,ro["token"]))
        random_version={**VERSION,"cardMode":"random"}
        p=oracle.create(random_version);r=http("/v1/rooms",random_version)
        rand_path="/v1/rooms/"+r["state"]["code"]
        def shape(hand):
            assert len(hand)==7 and all(c in {"CreateCube","CreateSphere"} for c in hand[:2])
            assert hand[2:4]==["Push","Pause"]
        shape(p["state"]["hand"]);shape(r["state"]["hand"])
        def refused(path,body,token=None):
            try:http(path,body,token)
            except HTTPError as e:return e.code
            raise AssertionError("request unexpectedly accepted")
        assert refused(rand_path+"/join",VERSION)==409
        joined=http(rand_path+"/join",random_version)
        shape(joined["state"]["hand"])
        assert http(rand_path,token=r["token"])["hand"]==r["state"]["hand"]
        assert http(rand_path,token=joined["token"])["hand"]==joined["state"]["hand"]
        assert refused(rand_path+"/turn",{"revision":2,"scenario":scene(-1)},token="x"*43)==403
        print("local Python/Rust protocol-2 transcript, retry, state, random hand shape and verdict match")
    finally:
        proc.terminate()
        try:proc.wait(timeout=5)
        except subprocess.TimeoutExpired:proc.kill();proc.wait()
if __name__=="__main__":main(sys.argv[1])
