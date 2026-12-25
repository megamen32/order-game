"""Official Streamable HTTP client exercises the same room service as WebGL."""
import asyncio
import json
import socket
import threading
import time
import unittest

try:
    import httpx
    import uvicorn
    from mcp import ClientSession
    from mcp.client.streamable_http import streamable_http_client
except ImportError as exc:
    raise unittest.SkipTest('install requirements-mcp.txt for MCP transport tests') from exc

from mcp_player import (create_player_mcp, _Players, MAX_REQUESTS, MAX_SESSIONS,
                        SESSION_IDLE_SECONDS, SESSION_MAX_AGE_SECONDS, REQUEST_WINDOW_SECONDS)
from server import BoundedServer, Rooms, PROTOCOL, TURN_SECONDS
from test_server import scene, VERSION


class PlayerMcpTests(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self):
        self.now = int(time.time() * 1000)
        self.rooms = Rooms(clock=lambda: self.now)
        self.room_server = BoundedServer(('127.0.0.1', 0), self.rooms)
        self.room_thread = threading.Thread(target=self.room_server.serve_forever, daemon=True)
        self.room_thread.start()
        self.room_url = f'http://127.0.0.1:{self.room_server.server_port}'
        self.host = await self.human_request('POST', '/v1/rooms', VERSION, expected=201)
        self.private = await self.human_request('POST', '/v1/rooms', {**VERSION, 'isPublic': False}, expected=201)
        self.code = self.host['state']['code']
        mcp = create_player_mcp(self.rooms)
        sock = socket.socket()
        sock.bind(('127.0.0.1', 0))
        self.port = sock.getsockname()[1]
        self.server = uvicorn.Server(uvicorn.Config(mcp.streamable_http_app(), log_level='error', lifespan='on'))
        self.thread = threading.Thread(target=self.server.run, kwargs={'sockets': [sock]}, daemon=True)
        self.thread.start()
        for _ in range(100):
            if self.server.started:
                break
            await asyncio.sleep(.02)
        self.assertTrue(self.server.started)
        self.url = f'http://127.0.0.1:{self.port}/mcp'

    async def asyncTearDown(self):
        self.server.should_exit = True
        await asyncio.to_thread(self.thread.join, 5)
        await asyncio.to_thread(self.room_server.shutdown)
        self.room_server.server_close()
        await asyncio.to_thread(self.room_thread.join, 5)

    async def human_request(self, method, path, data=None, *, token=None, expected=200):
        headers = {'Origin': 'https://spellduel.bezrabotnyi.com'}
        if token:
            headers['Authorization'] = f'Bearer {token}'
        async with httpx.AsyncClient() as http:
            response = await http.request(method, self.room_url + path, json=data, headers=headers)
        self.assertEqual(response.status_code, expected, response.text)
        self.assertEqual(response.headers.get('Access-Control-Allow-Origin'), headers['Origin'])
        return response.json()

    async def owner_grant(self, client, host=None):
        host = host or self.host
        code = host['state']['code']
        challenge = await self.invoke(client, 'get_join_challenge')
        grant = await self.human_request('POST', f'/v1/rooms/{code}/mcp-grant',
            {'confirm': True, 'side': 1, 'sessionChallenge': challenge['sessionChallenge']},
            token=host['token'], expected=201)
        self.assertEqual(grant['roomCode'], code)
        self.assertEqual(grant['side'], 1)
        return grant['grant']

    async def invoke(self, client, name, args=None, *, error=False):
        result = await client.call_tool(name, args or {})
        self.assertEqual(bool(result.isError), error, result.content)
        if error:
            return str(result.content)
        return result.structuredContent or json.loads(result.content[0].text)

    @staticmethod
    def join_args(code, grant, physics=None):
        return dict(room_code=code, consent_grant=grant, engine_version=VERSION['engineVersion'],
                    physics_version=physics or VERSION['physicsVersion'], protocol=PROTOCOL)

    async def test_peer_match_isolated_and_server_validated(self):
        async with streamable_http_client(self.url) as (read, write, _), ClientSession(read, write) as peer:
            initialized = await peer.initialize()
            self.assertTrue(initialized.protocolVersion)
            names = {tool.name for tool in (await peer.list_tools()).tools}
            self.assertEqual(names, {'list_rooms','get_rules','get_join_challenge','join_room','get_match','submit_turn','get_result'})
            rooms = await self.invoke(peer, 'list_rooms', dict(protocol=PROTOCOL, engine_version=VERSION['engineVersion'], physics_version=VERSION['physicsVersion']))
            self.assertEqual([item['code'] for item in rooms['rooms']], [self.code])
            self.assertNotIn('token', str(rooms))
            rules = await self.invoke(peer, 'get_rules')
            self.assertIn('CreateCube', rules['cardKinds'])
            await self.invoke(peer, 'get_match', error=True)
            await self.invoke(peer, 'join_room', self.join_args(self.code, 'wrong'), error=True)
            grant = await self.owner_grant(peer)
            # A different MCP session cannot spend a valid room-host grant.
            async with streamable_http_client(self.url) as (r2, w2, _), ClientSession(r2, w2) as second:
                await second.initialize()
                await self.invoke(second, 'get_match', error=True)
                await self.invoke(second, 'join_room', self.join_args(self.code, grant), error=True)
            await self.invoke(peer, 'join_room', self.join_args(self.code, grant, 'bad'), error=True)
            joined = await self.invoke(peer, 'join_room', self.join_args(self.code, grant))
            self.assertEqual(joined['side'], 1)
            self.assertEqual(joined['state']['status'], 'planning')
            self.assertNotIn('token', str(joined))
            self.assertNotIn(grant, str(joined))
            revision = joined['state']['revision']
            await self.invoke(peer, 'join_room', self.join_args(self.private['state']['code'], grant), error=True)
            async with streamable_http_client(self.url) as (r2, w2, _), ClientSession(r2, w2) as second:
                await second.initialize()
                await self.invoke(second, 'get_match', error=True)
                await self.invoke(second, 'submit_turn', {'revision': revision, 'scenario': scene(1)}, error=True)
                await self.invoke(second, 'join_room', self.join_args(self.code, grant), error=True)
            await self.invoke(peer, 'submit_turn', {'revision': revision, 'scenario': scene(-1)}, error=True)
            bad = json.loads(scene(1)); bad['rows'][0]['cards'] = [{'kind':'Forbidden','modifier':'None'}]
            await self.invoke(peer, 'submit_turn', {'revision': revision, 'scenario': json.dumps(bad)}, error=True)
            await self.invoke(peer, 'submit_turn', {'revision': revision - 1, 'scenario': scene(1)}, error=True)
            first = await self.human_request('POST', f'/v1/rooms/{self.code}/turn', {'revision': revision, 'scenario': scene(-1)}, token=self.host['token'])
            observed = await self.invoke(peer, 'get_match')
            self.assertTrue(observed['state']['blueReady'])
            self.assertEqual(observed['state']['blue'], '')
            self.assertEqual(observed['state']['amber'], '')
            self.assertEqual(observed['state']['deadlineUnixMs'], first['deadlineUnixMs'])
            final = await self.invoke(peer, 'submit_turn', {'revision': revision, 'scenario': scene(1)})
            self.assertEqual(final['state']['status'], 'finished')
            human = await self.human_request('GET', f'/v1/rooms/{self.code}', token=self.host['token'])
            self.assertEqual(final['state']['transcriptHash'], human['transcriptHash'])
            self.assertEqual(final['state']['blue'], human['blue'])
            self.assertEqual(final['state']['amber'], human['amber'])
            replay = await self.invoke(peer, 'submit_turn', {'revision': revision, 'scenario': scene(1)})
            self.assertEqual(replay['state']['transcriptHash'], final['state']['transcriptHash'])
            self.assertEqual(replay['state']['revision'], final['state']['revision'])
            changed = json.loads(scene(1)); changed['title']='changed'
            await self.invoke(peer, 'submit_turn', {'revision': revision, 'scenario': json.dumps(changed)}, error=True)
            result = await self.invoke(peer, 'get_result')
            self.assertFalse(result['serverAuthoritative'])
            self.assertEqual(result['transcriptHash'], human['transcriptHash'])

    async def test_private_grant_http_revocation_and_scope(self):
        code = self.private['state']['code']
        async with streamable_http_client(self.url) as (read, write, _), ClientSession(read, write) as peer:
            await peer.initialize()
            challenge = (await self.invoke(peer, 'get_join_challenge'))['sessionChallenge']
            grant_path = f'/v1/rooms/{code}/mcp-grant'
            payload = {'confirm': True, 'side': 1, 'sessionChallenge': challenge}
            await self.human_request('POST', grant_path, payload, token=self.host['token'], expected=403)
            await self.human_request('POST', grant_path, {**payload, 'confirm': False}, token=self.private['token'], expected=422)
            grant = (await self.human_request('POST', grant_path, payload, token=self.private['token'], expected=201))['grant']
            await self.human_request('POST', grant_path + '-revoke', token=self.private['token'])
            await self.invoke(peer, 'join_room', self.join_args(code, grant), error=True)
            visible = await self.invoke(peer, 'list_rooms', dict(protocol=PROTOCOL, engine_version=VERSION['engineVersion'], physics_version=VERSION['physicsVersion']))
            self.assertNotIn(code, [r['code'] for r in visible['rooms']])
            fresh = await self.owner_grant(peer, self.private)
            joined = await self.invoke(peer, 'join_room', self.join_args(code, fresh))
            self.assertEqual(joined['side'], 1)
            self.assertEqual(joined['state']['code'], code)
            self.assertNotIn('grant', joined['state'])

    async def test_deadline_and_transport_only(self):
        async with httpx.AsyncClient() as http:
            self.assertEqual((await http.get(self.url.replace('/mcp', '/sse'))).status_code, 404)
            self.assertEqual((await http.post(self.url.replace('/mcp', '/messages/'), json={})).status_code, 404)
            bad = await http.post(self.url, headers={'Origin':'https://untrusted.invalid','Content-Type':'application/json','Accept':'application/json,text/event-stream'},
                                  json={'jsonrpc':'2.0','id':1,'method':'initialize','params':{'protocolVersion':'2025-03-26','capabilities':{},'clientInfo':{'name':'test','version':'1'}}})
            self.assertEqual(bad.status_code, 403)
        async with streamable_http_client(self.url) as (read, write, _), ClientSession(read, write) as peer:
            await peer.initialize()
            grant = await self.owner_grant(peer)
            joined = await self.invoke(peer, 'join_room', self.join_args(self.code, grant))
            self.now += TURN_SECONDS * 1000
            late = json.loads(scene(1)); late['title']='too late'
            await self.invoke(peer, 'submit_turn', {'revision':joined['state']['revision'], 'scenario':json.dumps(late)}, error=True)
            after = await self.invoke(peer, 'get_match')
            self.assertEqual(after['state']['status'], 'finished')


class PlayerLimitsTests(unittest.TestCase):
    class Session:
        pass

    def test_rate_and_expired_seat(self):
        now = [0.]
        rooms = Rooms()
        adapter = _Players(rooms, clock=lambda: now[0])
        session = self.Session()
        for _ in range(MAX_REQUESTS):
            adapter.rules(session)
        with self.assertRaisesRegex(ValueError, 'rate exceeded'):
            adapter.rules(session)
        now[0] += REQUEST_WINDOW_SECONDS
        adapter.rules(session)
        now[0] += SESSION_IDLE_SECONDS
        with self.assertRaisesRegex(ValueError, 'session expired'):
            adapter.rules(session)

    def test_session_capacity_and_scope(self):
        now = [0.]
        adapter = _Players(Rooms(), clock=lambda: now[0])
        sessions = [self.Session() for _ in range(MAX_SESSIONS)]
        for session in sessions:
            adapter.rules(session)
        with self.assertRaisesRegex(ValueError, 'capacity reached'):
            adapter.rules(self.Session())
        # A client cannot hold an otherwise-valid SDK session forever.
        for _ in range(1, SESSION_MAX_AGE_SECONDS // (SESSION_IDLE_SECONDS - 1) + 1):
            now[0] += SESSION_IDLE_SECONDS - 1
            if now[0] < SESSION_MAX_AGE_SECONDS:
                adapter.rules(sessions[0])
        now[0] = SESSION_MAX_AGE_SECONDS
        with self.assertRaisesRegex(ValueError, 'session expired'):
            adapter.rules(sessions[0])


if __name__ == '__main__':
    unittest.main()
