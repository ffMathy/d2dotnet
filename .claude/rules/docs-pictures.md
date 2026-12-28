# The pictures in the docs are made again with every visual change

The user, 28 December 2026: "I'd also like to regenerate all screenshots in the docs and the site every time something
visual changes. Make a Claude rule for that part."

- Whenever a change alters something seen (the overlay, a panel, a card, the minimap, the pointer, how a map is drawn, the
  site's look), every picture of the README and the site (`docs/images`, and any other picture a page shows) that shows it
  is made again, in the same commit where it can be, else in the next one, as the next task: a picture that needs the
  running game is taken after the swap.
- All the pictures are looked at then, not only the one of the part changed: one that no longer shows what the code draws is
  made again too.
- A picture is of the real thing: the running game with the overlay on it (the trail), the minimap's own window, or the
  renderer's own output; never drawn or retouched by hand. It shows a telling moment, and no personal name or folder.
- Each picture's text beside it (its alt text and caption) is read again against the new picture.
- How each one is made is listed here, and a new picture adds its line:

| Picture | Made by |
|---|---|
| `docs/images/maps.webp` | Levels of a generated act, drawn with the way through them. |
| `docs/images/panels.webp` | A screenshot of the trail, with the overlay on it. |
| `docs/images/minimap.webp` | The minimap's window while the bot plays. |

- Old pictures are deleted when nothing shows them any more.
