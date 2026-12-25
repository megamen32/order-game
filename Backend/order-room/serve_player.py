"""Private local Order host: one process, one Rooms instance, two loopback ports.

This entry point intentionally has no configurable bind address, production
Host/Origin override, public ingress, or alternate room authority.
"""
import argparse
import json
import socket
import threading

import uvicorn

from mcp_player import create_player_mcp
from server import BoundedServer, Rooms

LOOPBACK = '127.0.0.1'


def port(value):
    try:
        parsed = int(value)
    except ValueError as exc:
        raise argparse.ArgumentTypeError('port must be an integer') from exc
    if not 0 <= parsed <= 65535:
        raise argparse.ArgumentTypeError('port must be between 0 and 65535')
    return parsed


def run(room_port=8080, mcp_port=8081):
    rooms = Rooms()
    # The browser service and MCP adapter receive the *same* canonical object.
    # Bind both sockets before starting either listener to fail closed on a
    # conflicting local port.
    room_server = BoundedServer((LOOPBACK, room_port), rooms)
    mcp_socket = None
    thread = None
    try:
        mcp_socket = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        mcp_socket.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        mcp_socket.bind((LOOPBACK, mcp_port))
        app = create_player_mcp(rooms).streamable_http_app()
        config = uvicorn.Config(
            app, host=LOOPBACK, port=mcp_socket.getsockname()[1],
            workers=1, lifespan='on', interface='asgi3', ws='none',
            proxy_headers=False, server_header=False, access_log=False,
            log_level='warning', timeout_keep_alive=5,
            limit_concurrency=64, timeout_graceful_shutdown=5,
        )
        mcp_server = uvicorn.Server(config)
        thread = threading.Thread(target=room_server.serve_forever, name='order-room-http', daemon=True)
        thread.start()
        # Local lifecycle evidence contains ports only, never a grant/token.
        print(json.dumps({'host': LOOPBACK, 'roomPort': room_server.server_port,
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
    parser.add_argument('--room-port', type=port, default=8080)
    parser.add_argument('--mcp-port', type=port, default=8081)
    args = parser.parse_args()
    if args.room_port and args.room_port == args.mcp_port:
        parser.error('room and MCP listeners require separate ports')
    run(args.room_port, args.mcp_port)


if __name__ == '__main__':
    main()
