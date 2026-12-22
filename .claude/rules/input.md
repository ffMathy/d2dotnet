# Input: never the real mouse or keyboard

The bot plays the game in the background, unfocused, while the user keeps the mouse and keyboard. All input is window
messages to the game plus the input hook in the game (it answers the game's cursor reads with the bot's aim, and blocks
the game's own `SetCursorPos`, `ClipCursor` and `SetForegroundWindow`; its guard stays on between runs). Never call
an API that moves the real pointer, injects input or takes the focus (`SetCursorPos`, `SendInput`, `mouse_event`,
`SetForegroundWindow`...): `NoRealInputTests` fails the build's tests on any. Something that seems to need the real
mouse is done through the hook instead.

Every unit the character acts on (a monster, a warp, a door, a chest, an NPC, an item) is targeted through the game's memory: the
unit is written in as the game's hovered unit while the click goes (`ClickTargets.Interact`), so the click lands on it
wherever the cursor is and never misses. Never aim at a unit by screen position, or search the screen for it, when the
hook is in; a new kind of target gets the same treatment. When such a click does nothing, the cause is the game's (where
the character stands, the unit's state), not the aim: find it, don't add screen searches.
