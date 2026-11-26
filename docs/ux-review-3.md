# UX review of the WPF application, round 3 (2026-11-26)

Third pass after `docs/ux-review.md` and `docs/ux-review-2.md` (all fixed). Sources: the renderings of
`tests/JetQueries.Wpf.Tests` (run of 2026-11-25, both themes) and the XAML/view models behind them. Nothing here
was clicked through in the running app; items that need that are marked *verify*.

Priorities: **P1** hurts daily work or safety · **P2** friction or inconsistency · **P3** polish.
Status (2026-11-26): fixed — the toolbar overflow (P1), amber for two things, the tab dot, untranslated session
states, date formats, "None" for no environment, connection editor and record view alignment (the cause was a UiKit
text box that applied its padding twice), the credential note's place. The rest is open.

## Query tab
- **P1 · The query toolbar is cut off at normal widths.** At a 1120 px wide query area the right end shows
  "Cor…" / "Commi…" (manual commit) and "Otomatik co…" (production). The toolbar is a `DockPanel` that clips;
  the database box alone is 200 px. Transaction controls are the ones that matter most on a production
  connection, and they are the ones that disappear. Fix: an overflow (`»`) menu, or below a width drop the
  labels of the transaction pair and the database box to icons/120 px, the way VS Code and DataGrip collapse
  toolbars.
- **P2 · Amber means two things.** A test connection's frame and tab are amber, and "Manual commit" is amber
  too. On a test connection in manual-commit mode the warning does not stand out from the frame. Give the
  transaction state its own cue (a filled badge with a count of pending statements, as DataGrip does), not
  the environment palette.
- **P2 · The environment is now said three times on a tab:** tint, top edge/outline, and the coloured dot in
  front of the title. With the tint the dot adds nothing; drop it when the tab has an environment (keep it for
  unmarked connections, where it shows "connected").
- **P2 · Text-glyph buttons.** "--", "AB", "ab" (comment, upper, lower case) read like labels, not buttons,
  and sit next to real icons. Use icons with tooltips or move them into the editor's context menu / command
  palette; they are rarely used compared with run, stop, format.
- **P3 · Status is said twice.** The result footer says "3 rows fetched · 0,010 s (0,002 s fetch) · 21:28:53"
  and the window status bar says "3 rows · 16 ms" at the same time, with different timings. Keep one (the
  footer), and use the status bar for the caret, connection and selection statistics.
- **P3** "Extensions: 4" in the status bar is developer information; move it to Help → About / the extension
  list.
- **P3** The "Rows/page" box in the record view is empty while the grid shows 200 *(verify)*.

## Results
- **P2 · Record view alignment.** Column names are bold and sit a few pixels higher than their values; the
  type column is far right with a wide gap. Same baseline, regular weight for names, the type right after
  the value (as in DataGrip's record view).
- **P3** The result footer has nine items in one row (refresh, rows/page, next, all, count, export, value,
  status text). On narrow windows the status text is the first to be cut. Group "next / all / count" as one
  pagination control and let the status text wrap or go into a tooltip.

## DBA screens
- **P2 · Database states are not translated** in the activity monitor: "engelliyor", "engellendi" are
  Turkish but "running", "sleeping", "suspended" come straight from the server
  (`ActivityMonitorViewModel.cs:465`). Translate the known states, keep the raw value in the tooltip.
- **P2 · Dates have three formats**: history uses a fixed `yyyy-MM-dd HH:mm` (`HistoryViewModel.cs:19`), the
  dashboard and database detail use the culture's `g` ("24.11.2026 23:00"), the health check prints what the
  provider sends ("2026-11-10 22:00"). Pick the culture format everywhere, with "today 21:28" / "yesterday"
  for recent items in history.
- **P3** The health check's fix script scrolls sideways in a narrow panel; wrap it or give it the full width
  under the explanation.
- **P3** The KPI cards (dashboard, activity, health) truncate their second line ("makinede…", "2,0 ya…")
  without a tooltip *(verify the tooltip)*.
- **P3** "Every [ ] 5 s" (auto refresh) reads as a stray checkbox. A single toggle button "Auto refresh: 5 s ▾"
  is clearer.

## Dialogs
- **P2 · Connection editor columns do not line up.** The right column starts about 10 px further right on
  the Server/Database row than on the Name/Environment row, and text boxes indent their text more than combo
  boxes. One grid with shared columns and one inner padding.
- **P2** The "no credential store" note sits under "Read-only", far from the "Save password" box it explains.
  Put it right under that box.
- **P3** "No environment" is shown as "● —" in the environment switch. Write "None".
- **P3** "Connection string" is not translated in the Turkish UI (the mode switch and the info bar). Either is
  fine as a term, but decide and keep it consistent with the rest of the resources.

## History
- **P3** In the light theme the list, the page and the preview are three close greys; the selected item is
  hard to tell from the rest. Use the card colour for the list and the selection token for the selected item.
- **P3** "Failed only" looks like an icon button, not a toggle; use a checkbox or a toggle-button state.

## Tests (not the product)
- The English text in some Turkish renderings ("rows fetched", "failed") comes from tests setting
  `CultureInfo.CurrentUICulture` while others render; the Turkish resources exist. Renders should set their
  own culture so screenshots can be trusted for reviews.
- `wpf-details-dark.png` renders the header on a white page (title invisible). The real window has a dark
  background, but the rendering should too.

## Compared with other tools
What JetQueries already does as well as or better than the others: environment frames and tabs (only
DataGrip colours tabs, and not the whole query), DBA screens with explanations and fix scripts (SSMS has
reports but no advice; DBeaver has neither), hover table cards, Ctrl+Click details, value completion,
remembered workspace, command palette.

Gaps, in the order they would be noticed in daily work:
1. **Execution plan** (SSMS, DataGrip, DBeaver, ADS all have it) — planned for Phase 3, but it is the first
   thing a SQL Server user misses after SSMS.
2. **Long-running query notification**: SSMS/DataGrip flash the taskbar or show a balloon when a query
   finishes while the window is in the background. No `TaskbarItemInfo` progress/flash today.
3. **Statement highlight on Ctrl+Enter**: DataGrip briefly highlights the statement it runs (and asks when it
   is ambiguous). JetQueries runs the statement at the caret without showing which one *(verify)*.
4. **Split editor / side-by-side tabs**: DataGrip, VS Code and SSMS allow two documents next to each other
   (comparing a test and a production result is a common case). No tab groups today.
5. **Customisable shortcuts** (keymap): DataGrip and DBeaver allow it; users coming from SSMS expect F5/
   Ctrl+E/Ctrl+R, from DBeaver Ctrl+Enter. A keymap preset ("SSMS", "DBeaver") would ease switching.
6. **Recent connections / start page**: DBeaver and TablePlus open with recent connections; JetQueries opens
   with the explorer only.
7. **Result comparison and pinned results** (DataGrip pins a result tab so the next run opens a new one).

## Suggested order
1. P1 toolbar overflow (small, safety-related).
2. Translations/date formats and the environment dot (small, consistency).
3. Connection editor alignment and record view alignment.
4. Taskbar notification + statement highlight (small features with high daily value).
5. Split editor and keymap presets (larger; a decision is needed).
