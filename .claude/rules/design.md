# Architecture and repository

The architecture is written down only here, in `.claude/rules` (the user, 18 December 2026: every architecture decision
and proposal is a rule, so that it is applied; the documents under `docs/architecture` were folded in and deleted, their
history is in git before commit "Rules: the architecture documents folded into the rules"). Read these before planning a
change to `src`:

- `architecture.md`: the promises every addition keeps (layers, roles, how it runs, how it changes).
- `projects-and-layers.md`: which project and which namespace holds what.
- `flow-and-interrupts.md`: the one flow, its safe points, the survival watch, interrupts and cancellation, the game's scope.
- `state-lifetimes.md`: where each piece of state lives.
- `actions-as-commands.md`: the direction of travel: their actions as commands on a bus, cross-cutting work as middleware.
- `class-profiles.md`: any class as data, the combat roles and services, the defaults per class.
- `roles-and-registration.md`: how a role is replaced, the conventions of a role's members, options records.
- `items-and-wishes.md`: the one answer to "does the character want this", bag and stash, crafting, defence, refused gear.
- `rejected-designs.md`: what was weighed and turned down, so it is not brought back.
- `repository.md`: what may lie in the repository's root.

A change that has to break one of these changes the rule first, in the same commit, with the reason.
