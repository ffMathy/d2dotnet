# A fix made in one place is made everywhere

A defect found in one place is a defect of its kind: before calling it fixed, search the whole repository for every
other place with the same pattern (the same fixed wait, the same missing check, the same wrong assumption about the
game) and fix them all in the same change.

- Search by the pattern, not only by the name: the same `DelayAsync` with a fixed time, the same early `return`, the same
  hand-typed number from a table, the same click without the same guard.
- Where the places can share one abstraction, move the fix into it and make them all use it (`architecture.md`: no
  duplicate code); never leave a second copy of the old way beside the new.
- Say in the commit which other places were changed, and which were looked at and left, and why.
