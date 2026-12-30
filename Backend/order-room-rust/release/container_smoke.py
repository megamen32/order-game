"""Run only inside the disposable hosted CI client container; no public network."""
import http.client
import ipaddress
import json
import os
import socket
import sys
import time

HOST = 'order.bezrabotnyi.com'
ORIGIN = 'https://spellduel.bezrabotnyi.com'
VERSION = {'protocol': 2, 'engineVersion': '7.0', 'physicsVersion': '7.0'}


def request(ip, method, path, *, host=HOST, origin=None, data=None, token=None, extra=None):
    conn = http.client.HTTPConnection(str(ip), 8080, timeout=2)
    headers = {'Host': host}
    if origin is not None:
        headers['Origin'] = origin
    if token is not None:
        headers['Authorization'] = 'Bearer ' + token
    if extra:
        headers.update(extra)
    body = None
    if data is not None:
        body = json.dumps(data).encode('utf-8')
        headers['Content-Type'] = 'application/json'
    try:
        conn.request(method, path, body=body, headers=headers)
        response = conn.getresponse()
        raw = response.read(64 * 1024 + 1)
        if len(raw) > 64 * 1024:
            raise AssertionError('unexpectedly large synthetic response')
        decoded = json.loads(raw) if raw else None
        return response.status, decoded, dict((k.lower(), v) for k,v in response.getheaders())
    finally:
        conn.close()


def smoke(ip):
    # The caller only accepts the script's fixed private CI address; never DNS.
    if ip != ipaddress.IPv4Address('172.31.253.11'):
        raise ValueError('expected isolated hosted CI room address')
    for _ in range(80):
        try:
            status, health, _ = request(ip, 'GET', '/healthz')
            assert status == 200 and health == {'ok': True, 'protocol': 2}, 'canonical health failed'
            break
        except (OSError, http.client.HTTPException):
            time.sleep(.1)
    else:
        raise AssertionError('isolated strict room did not become ready')
    assert request(ip, 'GET', '/healthz', host='example.invalid')[0] == 403
    assert request(ip, 'GET', '/healthz', origin='https://example.invalid')[0] == 403
    status, _, headers = request(ip, 'OPTIONS', '/healthz', origin=ORIGIN,
        extra={'Access-Control-Request-Method': 'GET', 'Access-Control-Request-Headers': 'Authorization, Content-Type'})
    assert status == 204 and headers.get('access-control-allow-origin') == ORIGIN
    assert request(ip, 'GET', '/mcp')[0] == 404
    assert request(ip, 'GET', '/admin')[0] == 404
    try:
        with socket.create_connection((str(ip), 8081), timeout=1):
            raise AssertionError('unexpected private player listener in production profile')
    except ConnectionRefusedError:
        pass

    status, created, _ = request(ip, 'POST', '/v1/rooms', origin=ORIGIN,
        data={**VERSION, 'isPublic': False, 'roomName': 'Fictional CI room'})
    assert status == 201 and created['state']['status'] == 'waiting'
    code, owner = created['state']['code'], created['token']
    # Ephemeral private test capability is used only to read its own synthetic room.
    status, retained, _ = request(ip, 'GET', '/v1/rooms/' + code, origin=ORIGIN, token=owner)
    assert status == 200 and retained['code'] == code and retained['status'] == 'waiting'
    print('strict canonical health, CORS, private synthetic room readback and absent auxiliary listener passed')


if __name__ == '__main__':
    if os.environ.get('ORDER_ROOM_HOSTED_SMOKE') != '1':
        raise SystemExit('run only in the isolated hosted smoke client')
    smoke(ipaddress.IPv4Address(sys.argv[1]))
