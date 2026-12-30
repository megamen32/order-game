# Rust room release packaging (unactivated)

The shipped PR #12 binary is **loopback only**. Its hosted artifact was built
and exercised at checkout tree `735a61595428d2b1d796ee4ad36cee38d44f85bb`
(run 52692289148, artifact 18219976432, actual merge 42ea5a13 has the same
source tree). That proves the binary's local process behavior, not a pod bind.
Do not use it as the production-pod image. The explicit `--production-pod`
profile must first be included in the exact integrated source and pass the
existing hosted locked release workflow (including its isolated image smoke).

## Build context and identities

The image recipe accepts only the existing approved `python:3.13-slim` runtime
base at its exact `sha256:...` image digest. It does not install dependencies,
compile Rust, retrieve an executable, or change the prior runtime base.
Prepare the isolated build context from the verified hosted artifact's inner
`order-room-linux-x86_64.tar.gz` (three regular files: `order-room-core`,
`manifest.json`, `SHA256SUMS`) plus this directory's `Dockerfile` and
`verify_release.py`. Verify the outer GitHub artifact digest, then the tar
SHA256SUMS, before constructing the context. Supply the independently verified
source tree, binary SHA256 and hosted run ID as mandatory build arguments,
not values inferred from an arbitrary artifact. The verifier checks the inner
hashes, provenance, exact x86_64 target, runtime glibc version and dynamic
library resolution in the approved image. No runtime credentials or room data
belong in this context or image.

The existing `order-room-rust-core.yml` hosted job now builds a disposable
image from the exact packaged tar after the locked native/wire/loopback tests.
It pins the observed existing Python base digest
`sha256:8ecf205d1da0963036b80808e1d91b2a92c6eb305ecf9e663b5b4934e33d0f1f`
(the operator observed it on the serving room at 19:27 MSK, 30 December).
An unresolved registry digest or incompatible ABI fails the job; neither a
mutable fallback nor a fresh binary build is used. It verifies the final image
binary hash and runs one production-pod container plus an independent client on
a disposable internal-only network. Health/Host/Origin checks, private fictional
room readback, missing player listener and graceful exit must pass before the
existing artifact upload. The same content-addressed smoke-tested image is then
saved as `order-room-production-image.tar.gz`, with a receipt
`order-room-production-image.json` identifying the image ID, base digest,
architecture, binary SHA, exact source tree/checkout and hosted run/attempt.
The receipt distinguishes the Docker containerd image target/index digest,
the exact platform-specific manifest descriptor captured from the running
smoke container, and its configuration digest. It verifies the saved OCI index
and descriptor hashes/sizes, the unique linux/amd64 runtime path, its linked
attestation (if present), config bytes and layers, and the Docker compatibility
manifest's same config/layers. The archive is then checksummed; the existing outer SHA256SUMS
covers both the image and receipt as well as the original binary tar. The same
seven-day hosted artifact now contains the deployable image: no second image
build is needed. No registry push or fleet import occurs in CI. An operator
must verify outer and inner hashes, load the exact image ID and use the
approved deployment identity without rebuilding it, then verify the actual
runtime through the normal authorized rollout.

## Stage, replace, rollback

`k8s-rust-stage.yaml.example` describes a separate zero-replica Deployment with
no Service, no route, no storage mount, an isolated selector and deny-network
policy. It is not an apply instruction. The internal production-pod arguments
are explicit. The Downward API supplies the actual pod IP, the canonical Host
is used for both `/healthz` probes (5/10 seconds), and the selected memory
profile deliberately does not enable durable storage or MCP. Use the existing
operator's stage/rollout flow only after the new exact image, selected node,
actual runtime ABI, network policy and isolated profile acceptance are verified.

The canonical authority remains `../../order-room/k8s.yaml`:
`order-game/order-room`, one replica, Recreate, selector `app: order-room`,
ClusterIP Service port 80 to named `http` port 8080. For the later authorized
replacement keep that Service and selector unchanged, preserve its node,
resource envelope, non-root security context and no service-account token;
use the explicit production-pod configuration and canonical probes from the
staging template. The isolated stage pod must not be a second live authority.
Verify that the approved exact image is present on the selected node before a
rollout; `imagePullPolicy: Never` is intentionally preserved.

Before replacing the live instance retain its previous image/config identity
and confirm the same running authority has no retained rooms, or obtain a
separate explicit owner acceptance of interruption/loss. A public empty list
is not proof. Only the normal authorized rollout may replace it, followed by
health and ordinary scoped protocol-2 acceptance on that exact revision. If
the replacement fails, rollback the previous configuration using the same
singleton rule. Replacing either memory-only process while it holds rooms
loses them; do not imply rollback restores memory, mounts a second copy, or
uses a Rust store as Python data. See `../PRODUCTION_READINESS.md` for the
remaining operator gates. No storage cutover, public routing or access changes
are introduced here.
