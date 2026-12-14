# 13. What changed from the proposals

The layered proposal is the base. These are the fixes and grafts, each answering a judge's finding:

| Finding | Resolution here |
|---------|-----------------|
| Tick guards inside `IGameState.Refresh()` make a read drink, throw and take screenshots | `IGameState` is pure; the reactions are `IHeartbeat.Beat()` at named safe points (principle 2, section 7.1) |
| About 50 interfaces, several with one implementation | Principle 6 prunes them to about 40 roles; `IGoldPolicy`, `IRepairPolicy`, `IShoppingPolicy`, `IArrivalPolicy`, `IPortalReturnPolicy`, `IOwnMissileFilter` and `IProgressionStrategy` are options records, constants beside their rule or profile data (section 5.8) |
| One encounter spread over three namespaces | Act-specific boss tactics live with their act's quests (section 3.2), plus a docs article per encounter |
| Exceptions as control flow; "no catch-alls" not enforced | Kept for fidelity; `NoSwallowedInterruptsTests` enforces it (principle 11) |
| Overlapping "what runs next" abstractions | One `IGoal` lists candidates and one `IActivitySelector` picks; level and funds are inputs to the selector; the next difficulty is the goal's last candidate |
| When profile roles are resolved (the class is known only in game) | A game scope opened after reading the class, with her context and profile, which the roles ask for each time; `ValidateScopes` (section 7.3) |
| Role members took `MainPlayer` or Bot-shaped parameters | One context parameter per member (section 5) |
| Seven class profiles at once, untested; melee never ran live | One class per stage, the Paladin first (melee proven), `[Preview]` until a live run (stages 44-50) |
| The input stack moved and changed in one stage | Verbatim move (17), then targeting (18), then the hook leak (19) |
| `_newGameForRoute`'s lifetime changed during a move | Kept once per process; any change is its own commit (section 8.1) |
| The async conversion merged with moving the quests | Behaviour moves first; async per namespace afterwards (60-64), with one documented bridge |
| Caching across calls enabled on the Idle log alone | The generation also moves on every clock wait, so a cached read is never older than the last input or pause (section 5.1) |
| Nothing enforced that every wait goes through the clock | `BannedApiAnalyzers` ban `Thread.Sleep`/`Task.Delay` (stage 15) and the real-input APIs (stage 4); the watchdog reports heartbeat gaps |
| SkillTraits claimed identical with no proof | `SkillTraitsTests` against Combat.cs's tables (stage 12) |
| Supervisor: a parallel reflex thread, a second input writer | Rejected (section 7.2); its safe points and interjections are kept |
| Supervisor: four nested DI lifetimes and an activity scope | One game scope, of her context and profile only; character state in a singleton or the store; per-call state as plain objects (section 7.3) |
| Supervisor: screen search allowed with the hook in | `ScreenSearchTargeter` only without a hook, tested (stage 18) |
| Supervisor: a utility selector to reproduce a fixed order | `PriorityActivitySelector`, the only one built; another is an `IActivitySelector` of one's own |
| Supervisor: `AppliesTo(CombatStyle)` too coarse | `AppliesTo(CharacterProfile)` |
| Incremental: the god class under a new name, an `InternalsVisibleTo` bridge | The partial-file split is only stage 5; moves go to public library types behind seam interfaces; no bridge into the SampleBot |
| Incremental: no per-game scope, so unit-id sets leak across games | Cleared on entering a new game by the `IGameLifecycleHandler`s, `OldGameForgotten` among them (section 8.3) |
| Incremental: a synchronous public API | Async with `CancellationToken` on every public action by stage 64 |

Grafted from the supervisor proposal: interjections (never nested), `IGameClock` as the single wait and safe point,
the banned-API analyzer, shadow mode, static forwarders early on, a reason string on every choice, `QuestSteps`,
`IFundsRequests`, `IImmunityPolicy`, the `Trapper` and `Stationary` combat kinds, `IMobility.CanCrossHiddenWalls`,
and the user-facing DI sample. Grafted from the incremental proposal: an interface only where a requirement needs
one, the partial-file split before any extraction, known bugs fixed one per commit with live proof, and a
`GameAgent` shaped by what the quests actually call on `Bot`.
