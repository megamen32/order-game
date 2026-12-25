"""Production Host/Origin policy verified on an ephemeral loopback-only host."""
import asyncio
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

try:
    import httpx
    from mcp import ClientSession
    from mcp.client.streamable_http import streamable_http_client
except ImportError as exc:
    raise unittest.SkipTest('install the optional MCP lock for pod-policy tests') from exc

from test_server import scene, VERSION

HOST='order.bezrabotnyi.com'
ORIGIN='https://spellduel.bezrabotnyi.com'
ROOT=Path(__file__).resolve().parent


class PodPolicyTests(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self):
        self.log=tempfile.TemporaryFile()
        self.proc=await asyncio.create_subprocess_exec(
            sys.executable,'-B','-u','-c','from serve_player import run; run(0,0,pod_transport=True)',
            cwd=str(ROOT),stdout=asyncio.subprocess.PIPE,stderr=self.log)
        self.addAsyncCleanup(self.stop)
        try:
            info=json.loads(await asyncio.wait_for(self.proc.stdout.readline(),10))
        except (ValueError,asyncio.TimeoutError):
            self.log.seek(0);self.fail('loopback policy harness failed: '+self.log.read().decode(errors='replace')[-1000:])
        self.assertEqual(info['host'],'127.0.0.1')
        self.room_port=info['roomPort']
        self.room_url=f'http://127.0.0.1:{self.room_port}'
        self.mcp_url=f"http://127.0.0.1:{info['mcpPort']}/mcp"
        self.http=httpx.AsyncClient()
        self.addAsyncCleanup(self.http.aclose)
        for _ in range(50):
            try:
                r=await self.http.get(self.room_url+'/healthz',headers={'Host':HOST},timeout=.2)
                await self.http.get(self.mcp_url+'/not-a-route',timeout=.2)
                if r.status_code==200:break
            except httpx.HTTPError:pass
            await asyncio.sleep(.05)
        else:self.fail('policy harness never became ready')

    async def stop(self):
        if self.proc.returncode is None:
            self.proc.terminate()
            try:await asyncio.wait_for(self.proc.wait(),5)
            except asyncio.TimeoutError:self.proc.kill();await self.proc.wait();self.fail('policy harness failed shutdown')
        self.log.close()

    async def human(self,method,path,data=None,token=None,expected=200,headers=None):
        h={'Host':HOST,'Origin':ORIGIN}
        if token:h['Authorization']='Bearer '+token
        h.update(headers or {})
        r=await self.http.request(method,self.room_url+path,json=data,headers=h)
        self.assertEqual(r.status_code,expected,r.text)
        return r.json()

    async def tool(self,client,name,args=None,error=False):
        r=await client.call_tool(name,args or {})
        self.assertEqual(bool(r.isError),error,r.content)
        if error:return None
        return r.structuredContent or json.loads(r.content[0].text)

    async def test_exact_hosts_and_origins_and_ordinary_guest(self):
        for host in ('127.0.0.1','order.bezrabotnyi.com:8080','untrusted.invalid','order.bezrabotnyi.com.evil.invalid'):
            self.assertEqual((await self.http.get(self.room_url+'/healthz',headers={'Host':host})).status_code,403)
        self.assertEqual((await self.http.get(self.room_url+'/healthz',headers={'Host':HOST+':443'})).status_code,200)
        self.assertEqual((await self.http.get(self.room_url+'/healthz',headers={'Host':HOST,'Origin':'https://untrusted.invalid'})).status_code,403)
        reader,writer=await asyncio.open_connection('127.0.0.1',self.room_port)
        writer.write(f'GET /healthz HTTP/1.0\r\nHost: {HOST}\r\nHost: untrusted.invalid\r\n\r\n'.encode());await writer.drain()
        self.assertIn(b'403',await reader.readline());writer.close();await writer.wait_closed()
        preflight={'Origin':ORIGIN,'Access-Control-Request-Method':'POST','Access-Control-Request-Headers':'authorization,content-type'}
        self.assertEqual((await self.http.options(self.room_url+'/v1/rooms',headers={**preflight,'Host':'untrusted.invalid'})).status_code,403)
        self.assertEqual((await self.http.options(self.room_url+'/v1/rooms',headers={**preflight,'Host':HOST})).status_code,204)
        request={'jsonrpc':'2.0','id':1,'method':'initialize','params':{'protocolVersion':'2025-03-26','capabilities':{},'clientInfo':{'name':'test','version':'1'}}}
        base={'Content-Type':'application/json','Accept':'application/json,text/event-stream'}
        for h in ({'Host':'untrusted.invalid'},{'Host':'order.bezrabotnyi.com:8081'},{'Host':'127.0.0.1'},{'Host':HOST,'Origin':'https://untrusted.invalid'}):
            r=await self.http.post(self.mcp_url,headers={**base,**h},json=request)
            self.assertIn(r.status_code,(400,403,421))
        duplicate_origin=await self.http.post(self.mcp_url,headers=[('Host',HOST),('Origin',ORIGIN),('Origin','https://untrusted.invalid'),('Content-Type','application/json'),('Accept','application/json,text/event-stream')],json=request)
        self.assertIn(duplicate_origin.status_code,(400,403,421))
        for suffix in ('/sse','/messages/'):
            self.assertEqual((await self.http.get(self.mcp_url.removesuffix('/mcp')+suffix,headers={'Host':HOST})).status_code,404)
        # Native remote clients may omit Origin; an approved browser Origin is
        # likewise accepted, without introducing wildcard origin permission.
        async with httpx.AsyncClient(headers={'Host':HOST+':443'}) as native_http:
            async with streamable_http_client(self.mcp_url,http_client=native_http) as (r,w,_), ClientSession(r,w) as agent:
                await agent.initialize()
                host=await self.human('POST','/v1/rooms',{**VERSION,'isPublic':False},expected=201);code=host['state']['code'];path=f'/v1/rooms/{code}'
                challenge=(await self.tool(agent,'get_join_challenge'))['sessionChallenge']
                grant=(await self.human('POST',path+'/mcp-grant',{'confirm':True,'side':1,'sessionChallenge':challenge},host['token'],expected=201))['grant']
                joined=await self.tool(agent,'join_room',{'room_code':code,'consent_grant':grant,'protocol':VERSION['protocol'],'engine_version':VERSION['engineVersion'],'physics_version':VERSION['physicsVersion']})
                self.assertEqual(joined['side'],1);self.assertNotIn('token',joined)
                revision=joined['state']['revision']
                first=await self.tool(agent,'submit_turn',{'revision':revision,'scenario':scene(1)})
                self.assertEqual(first['state']['amber'],'')
                final=await self.human('POST',path+'/turn',{'revision':revision,'scenario':scene(-1)},host['token'])
                observed=(await self.tool(agent,'get_match'))['state']
                self.assertEqual(final['transcriptHash'],observed['transcriptHash']);self.assertEqual(observed['status'],'finished')
        async with httpx.AsyncClient(headers={'Host':HOST,'Origin':ORIGIN}) as browser_http:
            async with streamable_http_client(self.mcp_url,http_client=browser_http) as (r,w,_), ClientSession(r,w) as agent:
                await agent.initialize()
                self.assertIn('get_join_challenge',{t.name for t in (await agent.list_tools()).tools})


class PodLaunchGateTests(unittest.TestCase):
    def test_nonpod_bind_rejected_before_socket_creation(self):
        from serve_player import run
        for kwargs in ({'listen_host':'0.0.0.0'}, {'pod_transport':True,'listen_host':'0.0.0.0'},
                       {'pod_transport':True,'listen_host':'192.0.2.1'}):
            with self.assertRaisesRegex(ValueError,'fixed production pod listener'):
                run(0,0,**kwargs)

    def test_staging_template_cannot_accidentally_publish(self):
        template=(ROOT/'k8s-mcp-stage.yaml.example').read_text()
        self.assertIn('REPLACE_WITH_APPROVED_INTERNAL_IMAGE_DIGEST',template)
        self.assertIn('REPLACE_WITH_APPROVED_STAGING_NODE',template)
        self.assertNotIn('kind: Service\n',template)
        self.assertNotIn('kind: Ingress\n',template)
        self.assertIn('ingress: []',template)
        self.assertIn('egress: []',template)
        self.assertIn('containerPort: 8080',template)
        self.assertIn('containerPort: 8081',template)
        self.assertIn('value: order.bezrabotnyi.com',template)
        self.assertIn('imagePullPolicy: Never',template)

    def test_pod_profile_requires_explicit_marker_and_fixed_ports(self):
        env={k:os.environ[k] for k in ('PATH','HOME','TMPDIR','LANG','LC_ALL') if k in os.environ}
        no_marker=subprocess.run([sys.executable,'-B',str(ROOT/'serve_player.py'),'--profile','pod'],env=env,capture_output=True,text=True,timeout=5)
        self.assertNotEqual(no_marker.returncode,0);self.assertEqual(no_marker.stdout,'')
        env.update(ORDER_MCP_PRODUCTION_POD='1',KUBERNETES_SERVICE_HOST='test-marker')
        wrong_port=subprocess.run([sys.executable,'-B',str(ROOT/'serve_player.py'),'--profile','pod','--mcp-port','0'],env=env,capture_output=True,text=True,timeout=5)
        self.assertNotEqual(wrong_port.returncode,0);self.assertEqual(wrong_port.stdout,'')


if __name__=='__main__':unittest.main()
