# Online acceptance fixtures

The two fixtures were generated and replayed twice with the **exact code used in the distributed Mac/iOS online preview**, commit 74fba82, Unity 7000.0.0b2, physics 7.0.0, protocol 1. Mac same-solver frame equality passed. The corresponding iPhone run has **not** been performed.

Each fixture has a complete scenario, Blue-only and Amber-only turn packets (matching the room API), and the Mac reference result.

| Fixture | Blue spell | Amber spell | Mac closing speed | Decisive contact/decision tick | Terminal tick | Verdict | Broken mask | Direct mask |
| --- | --- | --- | ---: | ---: | ---: | --- | ---: | ---: |
| clear-impact | CreateCube defaults; Push AimAtVial strength 0.300 (all other values defaults) | empty row | 6.926422 | 191 | 311 | LeftWins | 2 | 2 |
| threshold-impact | CreateCube defaults; Push AimAtVial strength 0.425 (all other values defaults) | empty row | 4.547365 | 130 | 250 | LeftWins | 2 | 2 |

The threshold fixture is only 0.047365 m/s above the direct-impact threshold (4.5 m/s), so it is a useful mixed-platform determinism check, not a balanced round.

After the external HTTPS endpoint is approved, run the actual delivered Mac and iPhone previews using the same room across different networks. Create the room on Mac, enter the code on iPhone, submit the Blue lane and an empty Amber lane. Check shared transcript hash, both visible verdicts and replay timing. For a conclusive physics comparison, instrument/report the actual device decision tick, terminal tick, broken mask and direct mask, not merely the server transcript or a screenshot of the winner. The current client reports verdict agreement only, not these extra fields; a device build with explicit result diagnostics may be required. Do not expose production secrets or alter existing game rooms for validation. Test expiration and repeated submission on a separate disposable room.
