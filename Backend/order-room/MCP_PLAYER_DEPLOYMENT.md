# Order production transport candidate: review gates, not rollout instructions

This candidate is source only. No image build, K3s apply, live service change,
access change or ingress publication has been done.

## Which listener is actually selected

The container and normal command still default to `--profile local`: both
listeners are bound to `127.0.0.1`. The local WebGL acceptance build flag is
not a release configuration and its marked output must never be deployed.

The reviewed `--profile pod` candidate requires the explicit
`ORDER_MCP_PRODUCTION_POD=1` marker, Kubernetes service environment and fixed
ports exactly 8080 (ordinary room HTTP) / 8081 (MCP). It then binds these two
ports inside the pod only. There is no CLI Host/Origin/address override. Those
startup checks prevent accidental local use; they are not network security or
permission boundaries. Kubernetes isolation and ingress policy still need
actual verification.

One process owns one `Rooms` object. The existing `/v1/rooms` API and SDK MCP
share its room credentials, waiting status, owner consent grant, simultaneous
turn deadline, validation and immutable transcript. The production room API
accepts exactly `Host: order.bezrabotnyi.com` or `order.bezrabotnyi.com:443`;
Origin is either absent (native client/health probe) or exactly
`https://spellduel.bezrabotnyi.com`. Its preflight uses the same approved
origin and existing Authorization/Content-Type headers. The MCP app applies
these exact authority checks before the SDK's own transport checks, rejecting
ambiguous duplicate Host/Origin headers as well. No arbitrary origin wildcard,
legacy SSE endpoint, administrative method or additional game credential is
introduced. Third-party browser origins would require separately reviewed
approval; native MCP clients may omit Origin.

## Private stage

The checked-in `k8s.yaml` describes the existing **source manifest**, not a
fresh read of live cluster state: `order-game/order-room`, one replica, Recreate
strategy, server-44 node selection, `python:3.13-slim` preloaded with
`imagePullPolicy: Never`, `/app/server.py` from `order-room-source` ConfigMap,
ordinary Service `80 -> 8080`. The live revision and actual node capacity must
be checked by the authorized deployment owner before changes.

`k8s-mcp-stage.yaml.example` is deliberately separate and not directly
applyable. It has invalid image/node placeholders until the authorized owner
provides the existing approved **internal immutable OCI image** and verified
staging node. The Dockerfile pins the base OCI index and transitive dependency
hashes; no Docker daemon/image build was available in the local source test.
Do not push an image to a new public registry. Use the existing private build,
admission and preload process verified by the deployment coordinator. The
stage copies the source manifest security context and resource envelope as a
starting point, then requires measured SDK memory/CPU before production.

After review, an isolated stage pod can use the explicit pod profile with
synthetic rooms only, no Service or ingress. Deny ingress/egress network policy
is included; the operator must verify that it is enforced before the stage is
started, not assume that CNI semantics are sufficient. Any operator-port-forward
used for stage acceptance must remain explicitly loopback-only and use the
canonical Host header. Room health probes specify that Host; they confirm the
ordinary room service only. An official MCP initialize plus actual private
browser host grant/join/turn/revoke is required independently before promotion.
The source test runs the pod's exact transport policy on a loopback socket;
no wildcard listener has been started or tested on a real network here.

## Preconditions for switching the actual singleton

1. Confirm the exact live Deployment/Service/ConfigMap/image digests and
   ownership against the source manifest. Do not assume whether another
   coordinator already changed them. Record the previous revisions and route
   as the rollback target.
2. Build/review the internal immutable image and verify it on a private stage;
   confirm existing approved ingress forwards the canonical Host and preserves
   practical Streamable HTTP limits and behavior. Keep the old public room API
   working throughout testing. No legacy SSE compatibility routes.
3. **Active-room drain/maintenance is a hard precondition.** The current room
   authority is memory-only and the source Deployment uses Recreate. Replacing
   or restarting it loses live room codes, seats, commitments and results.
   An empty public directory does not prove no private or active matches.
   Establish actual idle/maintenance state with the deployment owner and
   arrange for new rooms to stop while current play finishes. The source-only
   `Rooms.set_draining(bool)` and `Rooms.maintenance_status()` methods are an
   in-process test boundary for a future trusted local operator integration,
   not an HTTP/MCP route or a currently deployed maintenance control. They
   atomically stop new creation, allow existing rooms and grants to continue,
   and return only counts of all retained waiting/planning/finished rooms.
   Finished rooms and authenticated ongoing reads remain retained under the
   original idle TTL. Only `draining=true` plus zero retained rooms satisfies
   the restart gate; a planning timeout alone is not sufficient. Resume
   reverses the flag without altering any retained room.
   The existing deployed process has no such boundary and no durable state
   export. Installing this code still requires its first restart and explicit
   owner maintenance acceptance if retained rooms cannot be confirmed absent.
   This source-only test does not claim zero-loss migration, provide an
   executable live drain mechanism, or silently terminate rooms.
   If active-room state cannot be confirmed, do not switch the singleton.
4. Only after the above and authorized coordination: the candidate must
   replace, not run beside, the existing room authority. Preserve the existing
   ordinary HTTP Service mapping 80 -> 8080 and route; the new MCP port 8081
   needs its own intentionally scoped route to `/mcp` only. Canonical HTTPS,
   approved Host/Origin, no legacy paths, request/body/session/rate limits and
   existing owner-grant authorization must pass edge-to-client acceptance.

Rollback must restore the exact previous Deployment/ConfigMap/image and
Service configuration and remove only the newly approved MCP route. Because
room state is memory-only, rollback also loses any active rooms on the new
instance; the maintenance constraint applies in both directions. Do not
modify other host routes or SSO, change access policy, or claim that transcript
agreement is an independent physics verdict. The current browser replay is
verified locally; the MCP opponent does not yet run its own deterministic
physics or submit a peer verdict.
