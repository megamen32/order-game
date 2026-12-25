"""Order host: one process, one Rooms instance, two tightly scoped ports.

Default local profile binds loopback only. The explicit pod profile is a
candidate for coordinated deployment, not a public ingress or alternate room
authority. Host/Origin policy and production ports are fixed, not configurable.
"""
import argparse
import json
import os
import socket
import threading

import uvicorn

from mcp_player import create_player_http_app
from server import BoundedServer, Handler, PodRoomHandler, Rooms

LOOPBACK = '127.0.0.1'
POD_BIND = '0.0.0.0'
ROOM_PORT = 8080
MCP_PORT = 8081


def port(value):
    try:
        parsed = int(value)
    except ValueError as exc:
        raise argparse.ArgumentTypeError('port must be an integer') from exc
    if not 0 <= parsed <= 65535:
        raise argparse.ArgumentTypeError('port must be between 0 and 65535')
    return parsed


def run(room_port=ROOM_PORT, mcp_port=MCP_PORT, *, pod_transport=False, listen_host=LOOPBACK):
    # The HTTP/MCP production policy is separately exercisable over loopback
    # for synthetic tests. The only non-loopback bind is the fixed pod pair.
    if listen_host not in (LOOPBACK, POD_BIND) or (listen_host==POD_BIND and
        (not pod_transport or room_port!=ROOM_PORT or mcp_port!=MCP_PORT)):
        raise ValueError('only the fixed production pod listener pair may bind outside loopback')
    rooms = Rooms()
    # The browser service and MCP adapter receive the *same* canonical object.
    # Bind both sockets before starting either listener to fail closed on a
    # conflicting local port.
    room_server = BoundedServer((listen_host, room_port), rooms,
                                handler_class=PodRoomHandler if pod_transport else Handler)
    mcp_socket = None
    thread = None
    try:
        mcp_socket = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        mcp_socket.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        mcp_socket.bind((listen_host, mcp_port))
        app = create_player_http_app(rooms, pod_transport=pod_transport)
        config = uvicorn.Config(
            app, host=listen_host, port=mcp_socket.getsockname()[1],
            workers=1, lifespan='on', interface='asgi3', ws='none',
            proxy_headers=False, server_header=False, access_log=False,
            log_level='warning', timeout_keep_alive=5,
            limit_concurrency=64, timeout_graceful_shutdown=5,
        )
        mcp_server = uvicorn.Server(config)
        thread = threading.Thread(target=room_server.serve_forever, name='order-room-http', daemon=True)
        thread.start()
        # Local lifecycle evidence contains ports only, never a grant/token.
        print(json.dumps({'host': listen_host, 'roomPort': room_server.server_port,
                          'mcpPort': mcp_socket.getsockname()[1]}), flush=True)
        mcp_server.run(sockets=[mcp_socket])
        if not mcp_server.started:
            raise RuntimeError('private MCP listener did not start')
    finally:
        if thread is not None and thread.is_alive():
            room_server.shutdown()
            thread.join(timeout=5)
        room_server.server_close()
        if mcp_socket is not None:
            mcp_socket.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--profile', choices=('local','pod'), default='local')
    parser.add_argument('--room-port', type=port, default=ROOM_PORT)
    parser.add_argument('--mcp-port', type=port, default=MCP_PORT)
    args = parser.parse_args()
    if args.room_port and args.room_port == args.mcp_port:
        parser.error('room and MCP listeners require separate ports')
    if args.profile=='pod':
        # Accident guard, not an authentication boundary. The actual pod
        # isolation and approved ingress must be verified before rollout.
        if (os.environ.get('ORDER_MCP_PRODUCTION_POD')!='1' or not os.environ.get('KUBERNETES_SERVICE_HOST') or
            args.room_port!=ROOM_PORT or args.mcp_port!=MCP_PORT):
            parser.error('pod profile requires explicit deployment marker, Kubernetes environment, and fixed 8080/8081')
        run(ROOM_PORT,MCP_PORT,pod_transport=True,listen_host=POD_BIND)
    else:
        run(args.room_port, args.mcp_port)


if __name__ == '__main__':
    main()
