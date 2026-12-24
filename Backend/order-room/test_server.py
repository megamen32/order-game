import json, threading, unittest, urllib.request, urllib.error
from server import Rooms, BoundedServer, RequestError, empty_scenario, TURN_SECONDS

VERSION=dict(protocol=1,engineVersion="7000.0.0b2",physicsVersion="7.0.0")
def scene(side):return empty_scenario(side,VERSION["engineVersion"],VERSION["physicsVersion"])

class RoomsTests(unittest.TestCase):
    def setUp(self):
        self.now=100000000;self.rooms=Rooms(lambda:self.now)
        self.host=self.rooms.create(VERSION);self.code=self.host["state"]["code"]
        self.a=self.host["token"]
    def error(self,status,call,*args):
        with self.assertRaises(RequestError) as got:call(*args)
        self.assertEqual(got.exception.status,status)
    def test_two_seats_version_turn_idempotency_and_result(self):
        self.error(409,self.rooms.join,self.code,{**VERSION,"physicsVersion":"6.7.0"})
        b=self.rooms.join(self.code,VERSION)["token"]
        self.error(409,self.rooms.join,self.code,VERSION)
        self.error(401,self.rooms.get,self.code,"")
        self.error(409,self.rooms.submit,self.code,b,dict(revision=2,scenario=scene(1)))
        self.error(422,self.rooms.submit,self.code,self.a,dict(revision=2,scenario=scene(1)))
        self.error(409,self.rooms.submit,self.code,self.a,dict(revision=1,scenario=scene(-1)))
        aturn=self.rooms.submit(self.code,self.a,dict(revision=2,scenario=scene(-1)))
        self.assertEqual(aturn["activeSide"],1)
        self.assertEqual(self.rooms.submit(self.code,self.a,dict(revision=2,scenario=scene(-1)))["revision"],3)
        final=self.rooms.submit(self.code,b,dict(revision=3,scenario=scene(1)))
        self.assertEqual(final["status"],"finished")
        self.assertEqual(self.rooms.get(self.code,self.a)["transcriptHash"],final["transcriptHash"])
        x=dict(transcriptHash=final["transcriptHash"],verdict="LeftWins")
        self.rooms.result(self.code,self.a,x)
        self.assertEqual(self.rooms.result(self.code,b,x)["resultState"],"agreed")
    def test_timeout_and_expiry(self):
        b=self.rooms.join(self.code,VERSION)["token"]
        self.now+=TURN_SECONDS*1000
        self.assertEqual(self.rooms.get(self.code,b)["activeSide"],1)
        self.now+=TURN_SECONDS*1000
        self.assertEqual(self.rooms.get(self.code,b)["status"],"finished")
        self.now+=31*60*1000
        self.error(404,self.rooms.get,self.code,b)
    def test_public_room_browser(self):
        # Backwards-compatible default is private; only opted-in waiting rooms appear.
        public=self.rooms.create({**VERSION,"isPublic":True,"roomName":"Дуэль"})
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

    def test_room_browser_http(self):
        import urllib.parse
        srv=BoundedServer(("127.0.0.1",0),self.rooms)
        t=threading.Thread(target=srv.serve_forever,daemon=True);t.start()
        self.addCleanup(srv.server_close);self.addCleanup(srv.shutdown)
        room=self.rooms.create({**VERSION,"roomName":"Проверка","isPublic":True})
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
        s=request(path+"/turn",dict(revision=3,scenario=scene(1)),b["token"])
        self.assertEqual(request(path,token=a["token"])["transcriptHash"],s["transcriptHash"])

if __name__=="__main__":unittest.main()
