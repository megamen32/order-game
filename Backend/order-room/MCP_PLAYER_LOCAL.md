# Order MCP player: source-only local adapter

The current room service is still the authority for room seats, version checks,
planning deadlines, card/scenario validation, simultaneous submissions, and the
visible transcript. The adapter passes the same `Rooms` instance to the SDK
rather than creating a second game. No production route or K3s deployment is
changed by these files.

## Contract

- Official Python MCP SDK, stateful Streamable HTTP `/mcp` and JSON responses.
  No legacy `/sse` or `/messages/` routes. Local host validation and Origin
  rejection are enabled. The application's factory does not start a listener.
- `list_rooms`, `get_rules`, `join_room`, `get_match`, `submit_turn`,
  `get_result` are the only tools. There is no shell, generic network or admin
  interface. The room bearer stays in the adapter; MCP clients cannot read it or
  specify another seat's token. Public directory excludes private rooms.
- One ordinary second-player seat per SDK session. Own room state is retrieved
  through the existing authenticated room methods. Unrevealed opponent cards
  remain hidden until both commitments or shared timeout; the server still
  permits identical retry of a committed turn, rejecting altered retries.
- One-shot room-bound owner consent must be checked by a **trusted host callback**
  before `Rooms.join`; without a callback the adapter rejects all joins. A tool
  caller cannot self-attest approval. An invalid version after grant validation
  may consume the grant, intentionally failing closed. There is no user-facing
  grant issuance or production authorization service in this source-only phase.
- Room service bounds are retained; an MCP session has a 120-second idle timeout,
  a 30-minute maximum age, 30 tool requests per 10 seconds, 32 concurrent SDK and
  local player sessions, and a request body limit of 128 KiB. No background
  moves, no new room creation and no player-claimed physics result.

## Test

Install the optional dependencies from `requirements-mcp.txt` in a disposable
local environment and run:

```
python -m unittest -v test_server test_mcp_player
```

The transport tests start a loopback-only ephemeral server, use the official
MCP client for initialize, tools/list and tools/call, and use the same room
service as an ordinary human seat. The fixture authorizer permits only one
explicit, synthetic room grant. They check a forbidden origin and absent legacy
paths, wrong grant/version/side/card/revision, hidden turns, simultaneous
transcript equality, idempotent retry, deadline, session and rate bounds.

## Gate before publication

Implement and test trusted grant issuance/consumption in the actual owner's
match UI or authentication layer; the existing browser room service does not
provide that contract today. Integrate the SDK ASGI application with the same
running production singleton (or an explicitly scoped authenticated HTTP
adapter), with approved HTTPS Host/Origin/auth configuration and edge limits.
Verify real human WebGL vs official remote MCP client end-to-end, including a
verified deterministic physics preview/replay or headless engine. This adapter
exposes only peer agreement and the transcript, never claims server-authoritative
physics. Do not publish an unauthenticated MCP endpoint or use the local test
callback in production. Additional tools (`create_room`, physics preview) remain
roadmap items rather than silently broadening this local surface.
