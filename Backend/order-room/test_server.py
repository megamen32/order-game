import json, threading, unittest, urllib.request, urllib.error
from server import Rooms, BoundedServer, RequestError, empty_scenario, TURN_SECONDS

VERSION=dict(protocol=2,engineVersion="7000.0.0b2",physicsVersion="7.0.0")
def scene(side):return empty_scenario(side,VERSION["engineVersion"],VERSION["physicsVersion"])

class RoomsTests(unittest.TestCase):
    def setUp(self):
        self.now=100000000;self.rooms=Rooms(lambda:self.now)
        self.host=self.rooms.create({**VERSION,"isPublic":False});self.code=self.host["state"]["code"]
        self.a=self.host["token"]
    def error(self,status,call,*args):
        with self.assertRaises(RequestError) as got:call(*args)
        self.assertEqual(got.exception.status,status)
    def test_two_seats_version_turn_idempotency_and_result(self):
        self.error(409,self.rooms.join,self.code,{**VERSION,"physicsVersion":"6.7.0"})
        joined=self.rooms.join(self.code,VERSION)
        b=joined["token"]; start=joined["state"]
        self.assertEqual(start["activeSide"],0)
        self.assertFalse(start["blueReady"]);self.assertFalse(start["amberReady"])
        self.error(409,self.rooms.join,self.code,VERSION)
        self.error(401,self.rooms.get,self.code,"")
        self.error(422,self.rooms.submit,self.code,self.a,dict(revision=2,scenario=scene(1)))
        self.error(409,self.rooms.submit,self.code,self.a,dict(revision=1,scenario=scene(-1)))
        # Amber may commit first. The other client still has revision 2.
        after_b=self.rooms.submit(self.code,b,dict(revision=2,scenario=scene(1)))
        for state in (after_b,self.rooms.get(self.code,self.a),self.rooms.get(self.code,b)):
            self.assertEqual(state["status"],"planning")
            self.assertEqual(state["activeSide"],0)
            self.assertFalse(state["blueReady"]);self.assertTrue(state["amberReady"])
            self.assertEqual((state["blue"],state["amber"],state["transcriptHash"]),("","",""))
            self.assertEqual(state["deadlineUnixMs"],start["deadlineUnixMs"])
        self.assertEqual(self.rooms.submit(self.code,b,dict(revision=2,scenario=scene(1)))["revision"],3)
        altered=json.loads(scene(1));altered["title"]="changed"
        self.error(409,self.rooms.submit,self.code,b,dict(revision=3,scenario=json.dumps(altered)))
        final=self.rooms.submit(self.code,self.a,dict(revision=2,scenario=scene(-1)))
        self.assertEqual(final["status"],"finished")
        self.assertTrue(final["blueReady"] and final["amberReady"])
        self.assertEqual((final["blue"],final["amber"]),(scene(-1),scene(1)))
        self.assertEqual(self.rooms.get(self.code,self.a)["transcriptHash"],final["transcriptHash"])
        x=dict(transcriptHash=final["transcriptHash"],verdict="LeftWins")
        self.rooms.result(self.code,self.a,x)
        self.assertEqual(self.rooms.result(self.code,b,x)["resultState"],"agreed")

    def test_simultaneous_submissions_from_same_revision(self):
        joined=self.rooms.join(self.code,VERSION)
        b=joined["token"]; revision=joined["state"]["revision"]
        barrier=threading.Barrier(2); results=[]; failures=[]
        def submit(token,side):
            try:
                barrier.wait(timeout=3)
                results.append(self.rooms.submit(self.code,token,dict(revision=revision,scenario=scene(side))))
            except Exception as exc: failures.append(exc)
        threads=[threading.Thread(target=submit,args=(self.a,-1)),threading.Thread(target=submit,args=(b,1))]
        for t in threads:t.start()
        for t in threads:t.join(5)
        self.assertFalse(failures);self.assertEqual(len(results),2)
        final=self.rooms.get(self.code,b)
        self.assertEqual(final["status"],"finished")
        self.assertEqual((final["blue"],final["amber"]),(scene(-1),scene(1)))
        self.assertEqual(final["revision"],revision+2)
        self.assertEqual(sorted(r["status"] for r in results),["finished","planning"])

    def test_one_shared_timeout_preserves_committed_side(self):
        joined=self.rooms.join(self.code,VERSION); b=joined["token"]
        deadline=joined["state"]["deadlineUnixMs"]
        self.now+=TURN_SECONDS*1000-1
        committed=json.loads(scene(1));committed["title"]="Amber committed"
        first=self.rooms.submit(self.code,b,dict(revision=2,scenario=json.dumps(committed)))
        self.assertEqual(first["deadlineUnixMs"],deadline)
        self.now+=1
        final=self.rooms.get(self.code,b)
        self.assertEqual(final["status"],"finished")
        self.assertEqual(final["blue"],scene(-1))
        self.assertEqual(json.loads(final["amber"]),committed)
        self.error(409,self.rooms.submit,self.code,self.a,dict(revision=2,scenario=json.dumps({**json.loads(scene(-1)),"title":"late"})))

    def test_timeout_and_expiry(self):
        b=self.rooms.join(self.code,VERSION)["token"]
        self.now+=TURN_SECONDS*1000
        final=self.rooms.get(self.code,b)
        self.assertEqual(final["status"],"finished")
        self.assertEqual((final["blue"],final["amber"]),(scene(-1),scene(1)))
        self.now+=31*60*1000
        self.error(404,self.rooms.get,self.code,b)
    def test_old_protocol_rejected(self):
        self.error(422,self.rooms.create,{**VERSION,"protocol":1})

    def test_public_room_browser(self):
        # Default public; privacy remains opt-in and hides waiting rooms.
        public=self.rooms.create({**VERSION,"roomName":"Дуэль"})
        other=self.rooms.create({**VERSION,"isPublic":True,"roomName":"Не та версия","physicsVersion":"6.7.0"})
        listing=self.rooms.list_open(VERSION)
        self.assertEqual(listing,[dict(code=public["state"]["code"],name="Дуэль",players=1,capacity=2)])
        self.assertNotIn(self.code,str(listing))
        self.assertNotIn(public["token"],str(listing))
        self.rooms.join(public["state"]["code"],VERSION)
        self.assertEqual(self.rooms.list_open(VERSION),[])
        self.error(422,self.rooms.create,{**VERSION,"isPublic":"true"})
        self.error(422,self.rooms.create,{**VERSION,"isPublic":True,"roomName":"x"*41})
        expiring=self.rooms.create({**VERSION,"isPublic":True,"roomName":"Expired"})
        self.now+=31*60*1000
        self.assertEqual(self.rooms.list_open(VERSION),[])

    def test_random_room_private_hands_and_mode_negotiation(self):
        random_version={**VERSION,"cardMode":"random"}
        random_host=self.rooms.create({**random_version,"roomName":"Случайные"})
        code=random_host["state"]["code"]; a=random_host["token"]
        self.assertEqual(random_host["state"]["cardMode"],"random")
        hand=random_host["state"]["hand"]
        self.assertEqual(len(hand),7)
        self.assertGreaterEqual(hand.count("CreateCube")+hand.count("CreateSphere"),2)
        self.assertIn("Push",hand);self.assertIn("Pause",hand)
        self.assertEqual(self.rooms.list_open(VERSION),[])
        self.assertEqual([r["code"] for r in self.rooms.list_open(random_version)],[code])
        self.error(409,self.rooms.join,code,VERSION)
        joined=self.rooms.join(code,random_version); b=joined["token"]
        for token,expected in ((a,hand),(b,joined["state"]["hand"])):
            state=self.rooms.get(code,token)
            self.assertEqual(state["hand"],expected)
            self.assertEqual(len(expected),7)
            self.assertNotIn("opponentHand",state)
            self.assertNotIn("hands",state)
        self.error(422,self.rooms.create,{**VERSION,"cardMode":"invented"})
        self.error(409,self.rooms.join,self.code,random_version)

    def test_random_inventory_server_authoritative_and_function_count(self):
        random_version={**VERSION,"cardMode":"random"}
        host=self.rooms.create(random_version);code=host["state"]["code"];a=host["token"]
        b=self.rooms.join(code,random_version)["token"]
        hand=host["state"]["hand"]
        creator=next(c for c in hand if c in ("CreateCube","CreateSphere"))
        card=lambda kind:dict(kind=kind,modifier="None")
        def proposed(cards):
            value=json.loads(scene(-1));value["rows"][0]["cards"]=cards
            return dict(revision=2,scenario=json.dumps(value))
        too_many=hand.count("Push")+1
        self.error(422,self.rooms.submit,code,a,proposed([card(creator)]+[card("Push")]*too_many))
        # Function wrapping must not launder a repeated card past the budget.
        wrapped=dict(kind="Function",modifier="None",functionName="X",repeat=too_many,
                     functionNodes=[dict(parent=-1,kind="Push",modifier="None",repeat=0)])
        self.error(422,self.rooms.submit,code,a,proposed([card(creator),wrapped]))
        result=self.rooms.submit(code,a,proposed([card(creator),card("Push")]))
        self.assertTrue(result["blueReady"])
        self.assertEqual(result["hand"],hand)
        after=self.rooms.submit(code,b,dict(revision=2,scenario=scene(1)))
        self.assertEqual(after["status"],"finished")
        self.assertEqual(len(after["hand"]),7)
        # Legacy all-cards clients still use the same unrestricted protocol.
        self.rooms.join(self.code,VERSION)
        self.assertTrue(self.rooms.submit(self.code,self.a,proposed([card("CreateCube")]+[card("Push")]*10))["blueReady"])

    def test_random_room_http_directory_and_own_hand(self):
        import urllib.parse
        srv=BoundedServer(("127.0.0.1",0),self.rooms)
        t=threading.Thread(target=srv.serve_forever,daemon=True);t.start()
        self.addCleanup(srv.server_close);self.addCleanup(srv.shutdown)
        base=f"http://127.0.0.1:{srv.server_port}"
        version={**VERSION,"cardMode":"random"}
        random_host=self.rooms.create({**version,"roomName":"Случайные"})
        code=random_host["state"]["code"]
        def get(path,params=None,token=None):
            if params:path+="?"+urllib.parse.urlencode(params)
            headers={"Authorization":"Bearer "+token} if token else {}
            with urllib.request.urlopen(urllib.request.Request(base+path,headers=headers),timeout=5) as r:
                return json.load(r)
        self.assertEqual(get("/v1/rooms",VERSION)["rooms"],[])
        entries=get("/v1/rooms",version)["rooms"]
        self.assertEqual(entries,[dict(code=code,name="Случайные",players=1,capacity=2)])
        self.assertEqual(get("/v1/rooms/"+code,token=random_host["token"])["hand"],random_host["state"]["hand"])

    def test_room_browser_http(self):
        import urllib.parse
        srv=BoundedServer(("127.0.0.1",0),self.rooms)
        t=threading.Thread(target=srv.serve_forever,daemon=True);t.start()
        self.addCleanup(srv.server_close);self.addCleanup(srv.shutdown)
        room=self.rooms.create({**VERSION,"roomName":"Проверка"})
        url=f"http://127.0.0.1:{srv.server_port}/v1/rooms?"+urllib.parse.urlencode(VERSION)
        with urllib.request.urlopen(url,timeout=5) as r:
            data=json.load(r)
            self.assertEqual(data["rooms"],[dict(code=room["state"]["code"],name="Проверка",players=1,capacity=2)])
            self.assertNotIn(room["token"],str(data))

    def test_browser_cors(self):
        srv=BoundedServer(("127.0.0.1",0))
        t=threading.Thread(target=srv.serve_forever,daemon=True);t.start()
        self.addCleanup(srv.server_close);self.addCleanup(srv.shutdown)
        url=f"http://127.0.0.1:{srv.server_port}"
        origin="https://spellduel.bezrabotnyi.com"
        headers={"Origin":origin,"Access-Control-Request-Method":"POST","Access-Control-Request-Headers":"authorization, content-type"}
        with urllib.request.urlopen(urllib.request.Request(url+"/v1/rooms",method="OPTIONS",headers=headers),timeout=5) as r:
            self.assertEqual(r.status,204)
            self.assertEqual(r.headers.get("Access-Control-Allow-Origin"),origin)
            self.assertIn("authorization",r.headers.get("Access-Control-Allow-Headers","").lower())
        with urllib.request.urlopen(urllib.request.Request(url+"/healthz",headers={"Origin":origin}),timeout=5) as r:
            self.assertEqual(r.headers.get("Access-Control-Allow-Origin"),origin)
            self.assertIn("Origin",r.headers.get("Vary",""))
        with self.assertRaises(urllib.error.HTTPError) as got:
            urllib.request.urlopen(urllib.request.Request(url+"/v1/rooms",method="OPTIONS",headers={**headers,"Origin":"https://unrelated.example"}),timeout=5)
        self.assertEqual(got.exception.code,403)
        self.assertIsNone(got.exception.headers.get("Access-Control-Allow-Origin"))
        with self.assertRaises(urllib.error.HTTPError) as got:
            urllib.request.urlopen(urllib.request.Request(url+"/v1/rooms/unknown",headers={"Origin":origin}),timeout=5)
        self.assertIn(got.exception.code,(401,404))
        self.assertEqual(got.exception.headers.get("Access-Control-Allow-Origin"),origin)

    def test_http_roundtrip(self):
        srv=BoundedServer(("127.0.0.1",0))
        t=threading.Thread(target=srv.serve_forever,daemon=True);t.start()
        self.addCleanup(srv.server_close);self.addCleanup(srv.shutdown)
        url=f"http://127.0.0.1:{srv.server_port}"
        def request(path,data=None,token=None):
            headers={"Content-Type":"application/json"}
            if token:headers["Authorization"]="Bearer "+token
            with urllib.request.urlopen(urllib.request.Request(url+path,data=json.dumps(data).encode() if data is not None else None,headers=headers),timeout=5) as r:
                return json.load(r)
        self.assertTrue(request("/healthz")["ok"])
        a=request("/v1/rooms",VERSION)
        path="/v1/rooms/"+a["state"]["code"]
        b=request(path+"/join",VERSION)
        s=request(path+"/turn",dict(revision=2,scenario=scene(-1)),a["token"])
        self.assertEqual(s["revision"],3)
        self.assertEqual((s["blue"],s["amber"]),("",""))
        s=request(path+"/turn",dict(revision=2,scenario=scene(1)),b["token"])
        self.assertEqual(request(path,token=a["token"])["transcriptHash"],s["transcriptHash"])

if __name__=="__main__":unittest.main()
