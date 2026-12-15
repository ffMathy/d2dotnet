# Delays: every one over 200 ms is a bug

Whenever the bot is seen to wait, stand or hesitate longer than 200 ms (a slow click on a warp or NPC, a pause after
a teleport, a long "Idle" or "Slow" line in its log, a stretch of screenshots where nothing changes), find why and cut
it, there and then, as with any other issue: the log's Idle and Slow lines, timings added for it, the screenshots. Fix
the cause (a needless sleep, a search done again and again, a wait for something that already happened), not by
shaving a constant, and check after the swap that the delay is gone.
