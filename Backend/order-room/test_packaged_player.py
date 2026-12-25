"""Exercise the actual private packaged entry point, not a duplicated test host."""
import asyncio
import json
import importlib.util
import socket
import sys
import tempfile
import subprocess
import unittest

try:
    import httpx
    from mcp import ClientSession
    from mcp.client.streamable_http import streamable_http_client
except ImportError as exc:
    raise unittest.SkipTest('install the optional MCP lock for packaged tests') from exc

from test_server import scene, VERSION


class PackagedPlayerTests(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self):
        self.log = tempfile.TemporaryFile()
        self.proc = await asyncio.create_subprocess_exec(
            sys.executable, '-B', '-u', importlib.util.find_spec('serve_player').origin,
            '--room-port', '0', '--mcp-port', '0', stdout=asyncio.subprocess.PIPE, stderr=self.log)
        self.addAsyncCleanup(self.stop_process)
        try:
            line = await asyncio.wait_for(self.proc.stdout.readline(), timeout=10)
            self.endpoints = json.loads(line)
        except (ValueError, asyncio.TimeoutError):
            self.log.seek(0)
            self.fail('packaged entry point did not report listeners: ' + self.log.read().decode(errors='replace')[-1200:])
        self.assertEqual(self.endpoints['host'], '127.0.0.1')
        self.assertNotEqual(self.endpoints['roomPort'], self.endpoints['mcpPort'])
        self.room_url = f"http://127.0.0.1:{self.endpoints['roomPort']}"
        self.mcp_url = f"http://127.0.0.1:{self.endpoints['mcpPort']}/mcp"
        self.http = httpx.AsyncClient()
        self.addAsyncCleanup(self.http.aclose)
        for _ in range(50):
            try:
                ready = await self.http.get(self.room_url+'/healthz', timeout=.2)
                # Verify both listeners accept; initialize will follow.
                await self.http.get(self.mcp_url+'/not-a-route', timeout=.2)
                if ready.status_code == 200:
                    break
            except httpx.HTTPError:
                pass
            await asyncio.sleep(.05)
        else:
            self.fail('packaged listeners never became ready')

    async def stop_process(self):
        if self.proc.returncode is None:
            self.proc.terminate()
            try:
                await asyncio.wait_for(self.proc.wait(), timeout=5)
            except asyncio.TimeoutError:
                self.proc.kill()
                await self.proc.wait()
                self.fail('packaged host failed graceful termination')
        self.assertIn(self.proc.returncode, (0,-15))
        for name in ('roomPort','mcpPort'):
            if hasattr(self, 'endpoints'):
                with socket.socket() as sock:
                    sock.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1)
                    sock.bind(('127.0.0.1', self.endpoints[name]))
        self.log.close()

    async def human(self,method,path,data=None,token=None,expected=200):
        headers={'Origin':'https://spellduel.bezrabotnyi.com'}
        if token:
            headers['Authorization']='Bearer '+token
        response=await self.http.request(method,self.room_url+path,json=data,headers=headers)
        self.assertEqual(response.status_code,expected,response.text)
        self.assertEqual(response.headers['Cache-Control'],'no-store')
        return response.json()

    async def tool(self,client,name,args=None,error=False):
        result=await client.call_tool(name,args or {})
        self.assertEqual(bool(result.isError),error,result.content)
        if error:
            return None
        return result.structuredContent or json.loads(result.content[0].text)

    async def test_packaged_host_and_mcp_share_only_one_room_authority(self):
        # The ordinary room service remains the same WebGL HTTP interface.
        host=await self.human('POST','/v1/rooms',{**VERSION,'isPublic':False},expected=201)
        room=host['state']['code']; path=f'/v1/rooms/{room}'
        # No legacy transport or untrusted browser origin/Host are added.
        for suffix in ('/sse','/messages/'):
            self.assertEqual((await self.http.get(self.mcp_url.removesuffix('/mcp')+suffix)).status_code,404)
        payload={'jsonrpc':'2.0','id':1,'method':'initialize','params':{'protocolVersion':'2025-03-26','capabilities':{},'clientInfo':{'name':'test','version':'1'}}}
        headers={'Content-Type':'application/json','Accept':'application/json,text/event-stream'}
        self.assertEqual((await self.http.post(self.mcp_url,headers={**headers,'Origin':'https://untrusted.invalid'},json=payload)).status_code,403)
        self.assertIn((await self.http.post(self.mcp_url,headers={**headers,'Host':'untrusted.invalid'},json=payload)).status_code,(400,403,421))
        async with streamable_http_client(self.mcp_url) as (r,w,_), ClientSession(r,w) as agent:
            await agent.initialize()
            listed=await self.tool(agent,'list_rooms',{'protocol':VERSION['protocol'],'engine_version':VERSION['engineVersion'],'physics_version':VERSION['physicsVersion']})
            self.assertNotIn(room,[x['code'] for x in listed['rooms']])
            challenge=(await self.tool(agent,'get_join_challenge'))['sessionChallenge']
            grant=(await self.human('POST',path+'/mcp-grant',{'confirm':True,'side':1,'sessionChallenge':challenge},host['token'],201))['grant']
            joined=await self.tool(agent,'join_room',{'room_code':room,'consent_grant':grant,'protocol':VERSION['protocol'],'engine_version':VERSION['engineVersion'],'physics_version':VERSION['physicsVersion']})
            self.assertEqual(joined['side'],1)
            self.assertNotIn('token',joined)
            revision=joined['state']['revision']
            after=await self.tool(agent,'submit_turn',{'revision':revision,'scenario':scene(1)})
            self.assertEqual(after['state']['status'],'planning')
            human=await self.human('GET',path,token=host['token'])
            self.assertTrue(human['amberReady']);self.assertEqual(human['amber'],'')
            # Same canonical revision accepted for simultaneous human commit.
            final=await self.human('POST',path+'/turn',{'revision':revision,'scenario':scene(-1)},host['token'])
            observed=(await self.tool(agent,'get_match'))['state']
            self.assertEqual(final['transcriptHash'],observed['transcriptHash'])
            self.assertEqual(final['blue'],observed['blue'])
            self.assertEqual(final['amber'],observed['amber'])
            self.assertEqual(observed['status'],'finished')
            self.assertFalse((await self.tool(agent,'get_result'))['serverAuthoritative'])


class PackagedBoundaryTests(unittest.TestCase):
    def test_conflicting_mcp_port_rejects_whole_host(self):
        # A conflict must not leave a partial room-only listener or advertise
        # readiness. Both ports are acquired before any server starts.
        with socket.socket() as occupied:
            occupied.bind(('127.0.0.1',0)); occupied.listen()
            with socket.socket() as free:
                free.bind(('127.0.0.1',0)); room_port=free.getsockname()[1]
            child=subprocess.run([sys.executable,'-B',importlib.util.find_spec('serve_player').origin,
                '--room-port',str(room_port),'--mcp-port',str(occupied.getsockname()[1])],
                capture_output=True,text=True,timeout=5)
            self.assertNotEqual(child.returncode,0)
            self.assertEqual(child.stdout,'')
            with socket.socket() as rebound:
                rebound.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1)
                rebound.bind(('127.0.0.1',room_port))


if __name__=='__main__': unittest.main()
