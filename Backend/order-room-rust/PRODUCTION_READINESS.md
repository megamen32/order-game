# Protocol-2 room replacement: readiness gates

Source snapshot: `f5d56fe5e7ec5c9d1cc123d408486788fb237ba2`.
This is a source review and release checklist, not evidence from a running
deployment, permission to cut over, or a zero-loss migration procedure.

## Current authority and state

- The canonical source deployment in `../order-room/k8s.yaml` describes a
  singleton Recreate Python 3.13 room process, the source ConfigMap mounted at
  `/app`, port 8080, and a Service mapping port 80 to 8080. It has no room
  persistence volume. The separate MCP pod manifest is an example/staging
  contract, not evidence of its deployment.
- Python `Rooms` in `../order-room/server.py` retains room codes, seats, grant
  state, commitments and results in process memory. Its in-process maintenance
  methods expose only aggregate state and refuse new room creation while
  draining. **There is no existing ordinary live operator endpoint, durable
  export or import interface.** Installing a new version cannot recover the
  memory of the old process after it has exited.
- A public directory shows only public waiting rooms. Private waiting rooms,
  active matches and retained completed results can all exist when that
  directory is empty. The idle TTL is 30 minutes from last touch, and
  authenticated reads, turns and grant operations may renew it. Waiting a fixed
  duration from pausing new creation or from a turn timeout is not proof of
  zero retained rooms.
- The Rust protocol-2 local file store is a new, checked durable format with
  immutable record generations and a wall-clock watermark. It is not a
  Python-memory import or Python-compatible disk format. Storage and cold
  archive are explicitly opt-in; archive records cannot restore a live seat.
  A rollback to Python cannot read the Rust store.

## Evidence already obtained locally in hosted CI

At this source snapshot, the scoped hosted workflow verified 54 Rust tests,
locked build, protocol-2 Python/Rust wire parity and a real isolated compiled
process smoke using the existing pinned Python MCP client. The smoke covers
the default HTTP process and explicit local player mode, seven player tools,
one shared synthetic registry, owner-approved synthetic join, loopback-only
listeners and restart readback from a private temporary store. Bounded OS
termination and port rebind were tested; **graceful application drain was not**.

The subsequent local transport candidate handles SIGTERM (and Ctrl-C), pauses
new room creation before signalling both listeners, and waits for accepted
requests to finish instead of dying at signal delivery. The new
`shutdown_smoke.py` hosted acceptance checks both local profiles, refused
in-flight creation, acknowledged retained-room join, exit status, and exact
durable restart readback using fictional rooms and private temporary stores.
This candidate is not evidence until the exact compiled binary passes that
test. Transport shutdown is **not** a zero-retained authority drain. Open
streaming clients can delay graceful completion; a forced termination is not
proof of graceful shutdown. This does not create an operator maintenance
interface in the existing Python authority or authorize changing production.

The Rust binary defaults to the same loopback HTTP listener. The explicit
`--local-player` flag adds a loopback-only second listener. The opt-in
`--production-pod` profile instead requires the operator-provided IPv4 pod
address (`ORDER_ROOM_POD_IP`, from the orchestrator's own pod identity), the
canonical existing probe Host (`ORDER_ROOM_PROBE_HOST=order.bezrabotnyi.com`)
and `ORDER_ROOM_PRODUCTION_STORE=memory`. It binds exactly that private
address on port 8080, selects the existing strict Host/Origin router, and
refuses the optional player listener and private local store configuration.
This is source support for the same existing HTTP service, not evidence that
the production ingress, probe, image or rollout has been accepted. It creates
no default public listener, new route or MCP listener. Protocol 3 and the
checkpoint/horizon engine remain disabled.

The explicit memory profile preserves the current Python storage policy. Do
not claim it preserves retained rooms through restart or rollback. The
private local durable store remains local-only until a separately approved
exclusive production volume, backup, retention and archive budget exist.

## Synthetic authority identity and rollback checks

The isolated `cutover_smoke.py` fixture exercises the actual Python HTTP
handler on an ephemeral loopback port and its own in-process Rooms instance.
A second empty instance can incorrectly appear ready while the original still
serves private or active rooms. Only the original drain/status gate becomes
ready after the relevant idle retention expires, even when public listings
were empty throughout. The fixture also exercises the exact compiled Rust
candidate with a private temporary durable store: a fresh Python instance
cannot serve its acknowledged room, while restarting the exact Rust store
retains that capability. The internal Rust durable test additionally checks
that reopening a store recovers retained rooms without persisting an earlier
in-memory drain flag, and that expired historical records remain preserved.

These are isolated fixture tests, not operator capabilities of the existing
deployment. A future release needs an already-authorized in-process
maintenance integration that identifies the exact running authority, pauses
creation and returns only aggregate retention status for that same instance.
Installing such an integration by replacing today's memory-only Python
process would itself lose retained rooms. Until an existing approved control
path is demonstrated on that live authority, a lossless cutover is blocked;
an explicit owner decision accepting interruption or loss is separate.
The same identity, drain and retention gate applies when rolling back Rust
to Python. No public admin route, live probe or production state change is
introduced by these fixture tests.

## Required operator acceptance

1. Establish an exact release artifact from hosted locked tests and record its
   digest, previous artifact/configuration identity, intended environment and
   rollback contract. Do not copy test fixtures or synthetic artifacts into a
   production data directory.
2. With the current authority still running, the authorized operator must
   establish a supported maintenance boundary that stops **all new room
   creation** while existing authorized activity continues. Obtain aggregate
   confirmation of `draining=true` and `retained=0` for that same running
   authority, without reading individual room content, seat capabilities or
   secrets. An empty public list, health endpoint, timeout or observation of no
   traffic is not sufficient. In the currently documented Python deployment,
   the ordinary live maintenance/export boundary is missing. If zero retention
   cannot be verified through an already authorized operator capability, stop:
   there is no proven lossless migration. Any acceptance of a maintenance
   interruption or data loss is a separate explicit owner decision, not a
   consequence of this checklist.
3. Before any replacement, verify that the intended Rust production profile
   binds only the necessary approved interfaces, preserves the existing
   protocol-2 HTTP route, Host/Origin checks and room authority, and keeps any
   MCP route separately scoped to the existing owner-grant contract. The local
   adapter does not prove pod/network acceptance. Do not introduce a second
   active registry, public admin route, fallback authority or silent protocol
   downgrade. Any new private durable directory/persistent volume must be
   operator-owned, exclusive to one registry, compatible with the exact
   binary, and have a separately approved backup, retention and archive budget.
4. After authorization and verified drain only, use the normal operator
   rollout, checking exact image/digest, singleton ownership, health protocol,
   intended service/route and ordinary scoped client acceptance. Confirm no
   unexpected exposure or regressions, and verify state persistence using
   approved synthetic/staging fixtures rather than live room content.
5. Rollback must preserve the same authority and data constraints. Keep the
   previous artifact/configuration and compatible Rust store snapshot available;
   never mount the same live store in two processes. Replacing a running
   memory-only authority, or reverting to Python while Rust rooms are active,
   loses those rooms. Do not treat rollback as automatically lossless. Verify
   the same drain gate before changing authority in either direction and never
   delete archive/retained records as a shortcut.

The synthetic maintenance tests exercise the internal drain/status contract
with fictional rooms. They are not a live drain mechanism. Until the exact
release artifact and operator gates are proven, keep the current service
unchanged.
