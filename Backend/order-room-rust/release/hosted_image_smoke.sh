#!/usr/bin/env bash
# This check is intentionally hosted-CI only; do not run it on the owner's fleet.
set -euo pipefail
[[ ${GITHUB_ACTIONS:-} == true && ${RUNNER_ENVIRONMENT:-} == github-hosted ]]
: "${RUNNER_TEMP:?}" "${GITHUB_RUN_ID:?}" "${ORDER_ROOM_BASE_DIGEST:?}"
[[ $GITHUB_RUN_ID =~ ^[0-9]+$ && $ORDER_ROOM_BASE_DIGEST =~ ^sha256:[a-f0-9]{64}$ ]]
release=$(cd "$(dirname "$0")" && pwd)
context=$(mktemp -d "$RUNNER_TEMP/order-room-image-context.XXXXXX")
nonce=${context##*.}
network_name="order-room-image-smoke-$GITHUB_RUN_ID-$nonce"
image_name="order-room-image-smoke:$GITHUB_RUN_ID-$nonce"
network_id= room_id=
cleanup() {
    if [[ -n $room_id ]]; then docker rm -f "$room_id" >/dev/null 2>&1 || true; fi
    if [[ -n $network_id ]]; then docker network rm "$network_id" >/dev/null 2>&1 || true; fi
    # The disposable hosted runner owns this unique test image and context.
}
trap cleanup EXIT

# Build from the exact packaged tar, not a second compilation or mutable binary.
(cd "$RUNNER_TEMP/order-room-upload" && sha256sum --check SHA256SUMS)
tar -xzf "$RUNNER_TEMP/order-room-upload/order-room-linux-x86_64.tar.gz" -C "$context"
(cd "$context" && sha256sum --check SHA256SUMS)
binary_sha=$(awk 'NR==1 {print $1}' "$RUNNER_TEMP/order-room-built.sha256")
[[ $binary_sha =~ ^[a-f0-9]{64}$ ]]
[[ $(sha256sum "$context/order-room-core" | cut -d' ' -f1) == "$binary_sha" ]]
expected_tree=$(git rev-parse HEAD^{tree})
cp "$release/Dockerfile" "$release/verify_release.py" "$context/"
docker build --pull --network=none --platform linux/amd64 --tag "$image_name" \
    --build-arg "ORDER_ROOM_BASE_DIGEST=$ORDER_ROOM_BASE_DIGEST" \
    --build-arg "ORDER_ROOM_EXPECTED_TREE=$expected_tree" \
    --build-arg "ORDER_ROOM_EXPECTED_BINARY_SHA256=$binary_sha" \
    --build-arg "ORDER_ROOM_EXPECTED_RUN_ID=$GITHUB_RUN_ID" "$context"
image_id=$(docker image inspect --format '{{.Id}}' "$image_name")
[[ $image_id =~ ^sha256:[a-f0-9]{64}$ ]]
# In the Docker containerd store .Id is the top-level OCI target, not its config.
[[ $(docker image inspect --format '{{json .Descriptor}}' "$image_id" | python3 -c 'import json,sys; print(json.load(sys.stdin)["digest"])') == "$image_id" ]]
[[ $(docker image inspect --format '{{.Architecture}}|{{.Config.User}}|{{json .Config.Entrypoint}}' "$image_id") == 'amd64|10001:10001|["/opt/order-room/release/order-room-core"]' ]]
# Prove the final image carries the same binary as the hosted native tests.
image_sha=$(docker run --rm --platform linux/amd64 --network none --read-only --cap-drop ALL --security-opt no-new-privileges \
    --entrypoint sha256sum "$image_id" /opt/order-room/release/order-room-core | cut -d' ' -f1)
[[ $image_sha == "$binary_sha" ]]

# Emulate the pod Downward API with a specific RFC1918 address on an ephemeral
# internal-only Docker network. No external/published ports, mounts or daemon data.
pod_ip=172.31.253.11
network_id=$(docker network create --internal --subnet 172.31.253.0/24 "$network_name")
[[ $(docker network inspect --format '{{.Internal}}' "$network_id") == true ]]
room_id=$(docker create --platform linux/amd64 --network "$network_id" --ip "$pod_ip" --read-only --cap-drop ALL \
    --security-opt no-new-privileges --memory 160m --cpus 0.25 \
    --env "ORDER_ROOM_POD_IP=$pod_ip" --env ORDER_ROOM_PROBE_HOST=order.bezrabotnyi.com \
    --env ORDER_ROOM_PRODUCTION_STORE=memory "$image_id" --production-pod)
docker start "$room_id" >/dev/null
running_identity=$(docker inspect "$room_id" | python3 -c '
import json,sys
r=json.load(sys.stdin)[0]
h=r["HostConfig"]; n=r["NetworkSettings"]
assert r["State"]["Running"] and r["Config"]["User"]=="10001:10001"
assert h["ReadonlyRootfs"] and not h["Privileged"] and not h["PortBindings"]
assert not r["Mounts"] and all(value is None for value in (n["Ports"] or {}).values())
assert set(n["Networks"])=={sys.argv[1]} and n["Networks"][sys.argv[1]]["IPAddress"]==sys.argv[2]
print(r["Image"],r["ImageManifestDescriptor"]["digest"])
' "$network_name" "$pod_ip")
read -r container_image_id selected_manifest <<< "$running_identity"
[[ $container_image_id =~ ^sha256:[a-f0-9]{64}$ && $selected_manifest =~ ^sha256:[a-f0-9]{64}$ ]]
# Independent client container on the same isolated network, no host port mapping.
docker run --rm -i --platform linux/amd64 --network "$network_id" --read-only --cap-drop ALL \
    --security-opt no-new-privileges --env ORDER_ROOM_HOSTED_SMOKE=1 --entrypoint python3 "$image_id" - "$pod_ip" < "$release/container_smoke.py"
docker stop --time 5 "$room_id" >/dev/null
[[ $(docker inspect --format '{{.State.ExitCode}}|{{.State.OOMKilled}}' "$room_id") == '0|false' ]]
printf 'exact hosted image %s: strict isolated protocol-2 profile and graceful exit verified\n' "$image_id"

# Save the SAME content-addressed image that passed the container smoke, not a
# second build or mutable tag. It is an artifact only; no registry publication.
output="$RUNNER_TEMP/order-room-upload"
: "${GITHUB_RUN_ATTEMPT:?}"
checkout_sha=$(git rev-parse HEAD)
[[ $checkout_sha == "$GITHUB_SHA" ]]
docker image save "$image_id" | gzip -n > "$output/order-room-production-image.tar.gz"
python3 "$release/image_manifest.py" "$output/order-room-production-image.tar.gz" \
    "$output/order-room-production-image.json" "$image_id" "$ORDER_ROOM_BASE_DIGEST" amd64 \
    "$binary_sha" "$expected_tree" "$checkout_sha" "$GITHUB_RUN_ID" "$GITHUB_RUN_ATTEMPT" \
    "$selected_manifest" "$container_image_id"
(cd "$output" && sha256sum order-room-production-image.tar.gz order-room-production-image.json >> SHA256SUMS && sha256sum --check SHA256SUMS)
