# Order room replacement: functional core and local protocol-2 candidate

This crate contains a local-only HTTP room candidate and pure Rust core. The current Python
service remains the only production room route until an isolated Rust adapter
passes the entire protocol-2 contract suite and the deployer drains existing
rooms. Do not mount this crate as an alternate production service. Run the candidate on loopback with `cargo run --manifest-path Backend/order-room-rust/Cargo.toml`, after hosted tests pass.

## Rules and versions

One room configuration consists of a card pool (canonical shelf identities),
draw policy (unrestricted or random inventory), optional positive checkpoint
horizon and version tuple (protocol, engine, physics, rules schema, snapshot
schema). All and Random are presets of that configuration. A selected subset is
not another protocol or separate implementation. The configuration is immutable
after creation; a join must match it exactly. Protocol 2 accepts only the stock
unrestricted and random presets with no horizon. A new protocol 3 client must
agree on all rule and version values. Unknown protocols/schemas are refused.

Random draw uses independent secret entropy per seat provided by the I/O
adapter. Protocol 2 preserves the exact original distribution: two cube/sphere
creators, Push, Pause, three draws from the remaining shelf. Custom decks use
only allowed cards and include guaranteed Push/Pause only when selected.
The room view cannot expose the other hand, seed or uncommitted scenario.

## Time window and immutable past

A phase is a zero-frame snapshot and two editable player submissions until
each is committed. A committed turn is immutable; only an exact retry is
idempotent. Both seats can submit against the revision at opening. When both
are committed, a version-pinned deterministic engine runs for the configured
horizon. If it finds a winner, the game finishes. Otherwise it returns the
canonical frame at the horizon, seals both scenarios and the original frame,
and atomically starts a new phase with that returned frame as the zero frame.
Old phase numbers cannot be edited or resubmitted. Random cards used in a
sealed phase are removed from that seat's inventory. The unrestricted preset
keeps its selection available for future spells; frozen instances stay in
immutable history. No automatic random replenishment policy is invented here.
An engine error or storage/history bound refuses the transition without
discarding committed history. This initial bounded core caps held history at
64 phases / 4 MiB per room, in addition to scenario/snapshot limits; durable
storage must preserve the transcript before a larger history policy is enabled.

A real deterministic simulator must use the exact game rules and snapshot
schema identified by the version tuple. The existing game uses Unity client
physics; the current server only receives peer verdicts. There is no verified
Rust simulator or canonical Unity snapshot verification contract yet. Merely
having protocol 3 in the configuration does not advertise an HTTP capability:
without a registered matching engine, checkpoint start is explicitly refused.
Synthetic engines in tests prove state transitions, not gameplay physics.

## Replacement milestones before activation

1. **Implemented candidate:** pure version/deck/phase/consumption/visibility transitions.
   Source tests specify version mismatch, custom cards, private inventory,
   concurrent planning revision, retries, winner/no-winner and bounded immutable
   history. Hosted Rust test workflow is path-scoped; no cluster build.
2. **Protocol 2 candidate, proof pending:** a bounded Rust JSON validator with the
   existing canonical serialization, scenario topology and expanded function
   counts, exact legacy wire responses, room directory/version matching, two
   bearer seats and current grant semantics, 60s timeout with preserved commits,
   idempotent verdict agreement, TLS/CORS/Host and request-size protections.
   Port all remaining Python test fixtures and verify cross-implementation wire
   compatibility including canonical transcript SHA-256. Do not conflate
   peer verdict agreement with authoritative physics.
3. **Storage/effect boundary:** bounded repository interface and transaction
   per room, opaque session token hashing, independent entropy and clock,
   retention and drain gate. The current singleton stores in-memory rooms;
   never replace it while retained rooms exist. Store a durable append-only
   transcript and derived frame atomically if enabling multistage checkpoint
   rooms, including restart/readback tests and immutable rules/version retention.
4. **Protocol 3 integration:** publish explicit server capabilities and shared
   client settings schema. Implement a trusted engine or an explicitly verified
   deterministic replay/snapshot contract tested against a pinned game build.
   Old clients cannot enter newer rooms; active rooms retain their old pinned
   rules/runtime. Older runtime support can be retired only after such rooms
   expire/drain. Do not accept client-asserted frames as authoritative.
5. **Replace only after proof:** parity tests through the public HTTP entry
   point, synthetic compatibility and restart tests, verified deterministic game
   integration for the new mode, exact candidate CI, then drain/rollout under
   deployment authorization. Remove legacy runtime only after that proof.

A shared settings schema is preferable to treating presets as separate game
modes. The candidate includes the local HTTP endpoints, a synthetic registry, and a storage compare-and-swap interface; it intentionally contains no production configuration, production credentials, durable-storage activation or deployment. Private MCP player dual-port hosting remains to be ported or integrated with this same registry before replacement of that optional host. The wire validator rejects malformed inputs conservatively; compare exact error text and floating-point canonicalization across real protocol-2 fixtures before switching production. The old production Python deployment remains unchanged.

## Local durable protocol-2 candidate (not production)

Set ORDER_ROOM_PRIVATE_LOCAL_STORE to a pre-created operator-owned private
0700 Unix directory to opt into durable protocol-2 rooms on the loopback
binary. No default enables storage. Only one registry/store instance may own
the directory, and its trusted stable ancestor paths and single process are
operator requirements. Recovery refuses unexpected versions, retouched or
corrupt records, regressions of the persisted wall-clock watermark, and any
unexpected inventory changes. Seat/grant secrets are represented only by
hashed authority in private files; public HTTP views never include them.

Each room transition is staged, CAS-persisted with immutable replay prefix
and directory fsync, then published. Unknown CAS outcome blocks the registry
until recovery verifies exact retained records and directory durability;
visibility is not proof of durable acknowledgement. A refused client mutation
may still durably commit independent wall-clock metadata or the normal timeout
transition (auto-committing an empty turn). This never acknowledges or partially
publishes the rejected client mutation.
The persisted wall-clock high-water prevents old expired records reviving
after a backward clock adjustment/restart. The default store keeps expired records for operator archival: 128
simultaneous active rooms, 512 retained active/recent identities, and explicit
refusal of new creation at the retention cap. No deletion/production archival
policy is installed. A separate opt-in library archive is described below;
the binary does not enable it. Production release still needs an approved
archive budget and operator policy plus fsync/lock/latency measurements: this
conservative candidate may persist clock/touch state for every poll. Do not
mount live data into its tests.

The isolated MCP player contract shares the exact Registry Arc with HTTP,
preserves one seat per real SDK session, idle/lifetime/rate limits, private
tokens, and ordinary explicit one-use consent grants. The actual SDK transport
and atomic dual listener binding remain unimplemented; no extra public join
route or MCP activation exists in this candidate.

### Opt-in non-destructive cold archive (library only)

A trusted operator may explicitly construct `FileRoomStore::open_with_archive`
with `ArchiveConfig { max_records, max_bytes }` and a pre-created private 0700
`cold-archive/` subdirectory of the active store, on the same local Unix
filesystem and under the same exclusive owner. There are no automatic
production defaults, no retention duration invented beyond the existing
protocol-2 TTL, and no CLI, HTTP or environment switch enabling this policy
in the room binary. Both count and total encoded room-record bytes must fit
the configured archive allowance. The independent durable reservation index
is also hard-bounded at 100,000 identities and 16 MiB canonical encoded
metadata, not part of the room-record byte budget. Metadata markers are
excluded from that record-byte count. These are source safety bounds, not
chosen production retention or budget values.

The paired checksummed archive identity markers bind the active store to
its archive. A checksummed exact reservation index in the active store binds
each archived room key to its canonical record SHA-256 and length. Once
present, default store open refuses; opt-in reopen must match both markers
and validate the bounded index and archive inventory. A missing, corrupt,
mismatched or incomplete marker/index fails closed, not repaired
automatically. Never remove these identities to reset admission. If initial
creation of identity/index metadata is interrupted, operator reconciliation
is required before use. If the archive has any records, recovery requires
the existing checksummed wall-clock high-water even with zero active files. As with the active store, exclusive trusted directories and one
live store instance are required.

Trusted maintenance can call `Registry::archive_expired(now, max_rooms)`
to move only already-expired records, oldest first, up to the explicit
batch limit. It first validates the selected batch against the archive
count and byte budget. Insufficient budget refuses the batch without moving
any room. Each move atomically renames the exact canonical room record on
the same filesystem, fsyncs both directories and verifies exact readback.
No existing archived path may be overwritten. The exact key reservation
is fsynced in the independent root index before rename. Any uncertain move
blocks further registry access until restart/recovery validates both
directories. Recovery finishes only an already-reserved move whose exact
source hash/length still match and destination is absent; missing both
records, duplicate paths or a changed record refuse without guessing or
discard. Previously acknowledged moves remain archived even if a later
record fails. An accidentally missing archived record cannot silently
release its key: the independent reservation is still present. There is
never automatic deletion, overwrite or ID reuse within the exclusive
trusted-directory contract; active CAS checks the reserved identities, and
active/recent inventory entries are released only after durable move
acknowledgement. A budget-exhausted archive
requires an explicitly larger approved budget or an independently reviewed
operator archival policy; it cannot silently discard history.

Expired rooms remain inaccessible by the protocol-2 public room route, and
archive contents cannot restore a live seat. Trusted internal readback can
return completed replay bytes and a separate peer-result projection; neither
exposes private active scenario, seat/grant digests or opponent hand, and
peer agreement is still non-authoritative. The full exact private record
remains preserved in the archive including incomplete historical state.
No production directory has been created or accessed by this implementation.
