# Match archive v1

The portable `order-match-*.order.json` contains compact JSON only: version,
Unity/physics versions and tick settings, mode, an actual seed when the local
hand RNG exists, chronological snapshots of visible layouts, the current
draft/final step, and result. The inner `layout` is the existing validated
sandbox scenario JSON. Card order, lane slots, nested functions and all
parameters/timeline information use that codec. No physical frames or meshes
are stored. Every committed local turn has a snapshot, even if its layout did
not change. Hand inventory is included when the hand is actually known.

Protocol 2 PvP has simultaneous private planning: before reveal, only the
local side's visible layout is stored. Readiness is an observation, not
evidence of the hidden opposing submitted cards or a server timeout fallback.
After reveal both authoritative committed layouts are captured, including the
outcome once replay resolves. Earlier hidden drafts cannot be reconstructed.
No room code, access token, server URL, transcript hash or account details
are exported. Export does not submit, finish, stop, or mutate the match.

The WebGL export uses a local browser download. Import reads a user-chosen
local file only. Native export writes under the application's sandbox
match-exports directory. Import is sandbox-only: validate the whole file
before showing step choices, save the previous sandbox as a named scenario,
and apply the chosen layout as an independently editable sandbox. A physics
version mismatch is shown using the existing warning. Unknown schema, invalid
cards and a contradictory hidden-side payload are rejected. The codec
explicitly rejects exports exceeding 16 MiB or 4096 history entries rather
than silently dropping old turns.

Tests:

```sh
node Tools/test_web_match_archive.cjs
Unity -batchmode -nographics -projectPath "$PWD" \
  -executeMethod SpellDuel.MatchArchiveSmoke.Run -quit -logFile -
```

The Unity smoke also runs as part of the existing ArenaEditor.Smoke.
