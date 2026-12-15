# 12. Migration plan

## 12.1 Rules for every stage

- **One sitting, one stage.** Each stage is a branch of a few commits that one engineer finishes in one sitting. It
  ends with the solution building, the tests green (filtered: `--filter "FullyQualifiedName!~D2Dotnet.Tests.Maps"`,
  every command wrapped in `timeout`), and the bot playing.
- **Live proof.** Every stage that touches behaviour ends with a `--trail` run of what it touched. The engineer
  looks at the screenshots, checks they show what the log claims, and shows the telling ones (start, mid-fight,
  kill, quest done, anything that went wrong) as the run goes. The Idle and Slow lines are compared with the
  baseline of stage 1: a new stretch over 200 ms is a regression that blocks the stage.
- **Swapping while the bot runs.** Build to another folder with `-o` (the `bin` folder is locked while the bot
  runs), never at the same time as a swap build (they share `obj`), then swap through `supervise.sh`'s hold file.
- **Strangler forwarders.** When code moves, the old member on `Bot` stays as a one-line forwarder, so the quest
  and town files keep compiling. Forwarders are deleted at stage 69 (done: `Bot` is gone).
- **Migration seams.** Code that moves into the library before something it calls has moved calls it through a
  seam interface in `D2Dotnet.Automation.Migration` (for example `ILegacyFight { void FightNearby(); }`),
  implemented by `Bot`. A seam lists only the members still needed, is the only exception `LayeringTests` allows,
  and disappears when its last member moves. No `InternalsVisibleTo` bridge into the SampleBot is used. (Since stage 69
  there is no seam and no exception.)
- **Verbatim first.** A move changes namespaces, turns `Bot` parameters into constructor dependencies and statics
  into instance members. It changes nothing else, and the comments move with the code. A behaviour change is its own
  commit (`behaviour: ...`) with its own live proof. A rewritten decision runs in shadow mode first.
- **Golden tests before a move.** Any pure decision a stage moves is pinned by a golden test over recorded
  snapshots before the move, and must still pass after it.
- **Any problem seen in a live check is fixed at its root** before the stage closes (.claude/rules), with the evidence
  (log, screenshots, memory, a diagnostic line) in the commit message.

## 12.2 Stages

- [Phase A: safety net](log/a-safety-net.md): stages 1 to 6
- [Phase B: projects and facts](log/b-projects-and-facts.md): stages 7 to 13
- [Phase C: plumbing that removes statics, behaviour unchanged](log/c-plumbing.md): stages 14 to 16
- [Phase D: input and steps](log/d-input-and-steps.md): stages 17 to 22
- [Phase E: actions](log/e-actions.md): stages 23 to 39
- [Phase F: any class](log/f-any-class.md): stages 40 to 50
- [Phase G: activities and goals](log/g-activities-and-goals.md): stages 51 to 64
- [Phase H: host, tools, overlay, cleanup](log/h-host-tools-overlay.md): stages 65 to 71

## 12.3 Order and parallel work

Stages 1-16 run strictly in order. In phase D, 21 and 22 can run beside 20. In phase E, the town stages (37-39)
can run beside navigation (28-33) and combat (34-36), since they touch different partial files. Phase F's class
stages (45-50) are independent of each other once 44 is done. Phase G needs phase E and stage 40.
