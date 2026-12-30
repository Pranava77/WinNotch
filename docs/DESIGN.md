# Site design

The WinNotch site uses the same design system as the
[Xotch site](https://github.com/Pranava77/Xotch/blob/main/docs/DESIGN.md): the same colours, type,
motion, notch navigation, buttons and section layouts. Read that file for the rules. If the system
changes there, change `site.css` here too, because the two are copies.

Static files, no build step, served by GitHub Pages from `docs/`.

## What is WinNotch's own

- **The open notch in the hero works.** Xotch shows a screenshot there. Here it is a web copy of the
  app's six pages with sample content. It is black in both themes, like the app.
- **The closed notch changes size** for each live item, as the app does. This is the one place that
  animates width and height.
- **The poster is about sound:** "Song down. Call up. Mic off."
- **Text inside the notch** uses the system font, which is Segoe UI on Windows.
- **Wallpaper** behind the closed notch matches the app screenshots in `images/`.
- There is no comparison page, so nothing here covers page changes or comparison tables.

## Keeping it right

- New features go in the `#features` list, and leave `#next` once they ship.
- Every number on the page comes from a test or the app itself. Do not add one without a source.
- The version is read from GitHub's newest release. The one written in `index.html` is the fallback.
- `site.js` counts visits and download clicks with GoatCounter (the last block, also in Xotch). It sets no
  cookies and loads no outside script. If what it sends changes, change the note under `#privacy` too.
- `images/mascots` holds Kamran Ahmed's page-mascot sheets (MIT). Keep the licence file and the credit
  in the footer.
