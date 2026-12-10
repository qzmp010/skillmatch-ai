# Interface

A desktop-first interface built with React and Material UI that also works at tablet and phone widths.

## Layout and navigation

- The navigation bar comes first on every page: **Employees** (the home page), **Projects**, **Compare matches**,
  **Evaluation** and **System status**.
- Every page, including loading, empty, error and not-found states, ends with one shared footer:
  "SkillMatch AI — Demonstration using fictional employee and project data."
  The footer sits at the bottom of short pages and after the content on long ones; it never overlays content.
- Pages load on demand inside the shared layout, so the header and footer stay visible while a page loads.
- Unknown addresses show "Page not found" with a link to Employees.

## Pages

- **Employees:** search by name, title or skill; filter by availability; paginated table. The form has a skill picker
  (a new skill can be added inline), optional proficiency and years, certification rows, a summary (≤ 1,000
  characters) and experience text (≤ 4,000) with character counters. Over-long text is rejected, never truncated.
  Cancel discards changes, and existing skills are never removed silently.
- **Projects:** list, filter by status, view, edit and archive. Description (≤ 4,000 characters), required and
  preferred skills, optional minimum years, and an "Availability required" checkbox.
- **AI skill extraction** (both forms): **Extract skills** sends only the experience or description text. Each
  suggestion shows its supporting quote and can be accepted, changed or rejected. For projects, a validated required
  or preferred kind is preselected and can be changed; otherwise the person chooses. Accepting changes only the form,
  and only Save stores it. Editing the text makes pending suggestions outdated. Extraction isn't available for
  projects reserved for evaluation.
- **Compare matches:** choose a project and select **Run matching**. Shows the confirmed requirements, the number of
  eligible and excluded employees (with counts per failed qualification), then traditional and hybrid results side by
  side, with rank changes, compatibility scores ("not a probability"), matched and missing skills, evidence and an
  expandable score explanation. A switch adds an AI-powered column. When AI-powered matching is unavailable, a
  warning names the failures and only traditional results are shown. A project with no eligible employees explains
  why. Projects reserved for testing are listed but can't be selected.
- **Evaluation:** a read-only dashboard of the matching comparison: summary cards, how the three approaches work, how
  they were tested, bar charts for each measure, results by project and a short conclusion. Every number comes from the
  saved `summary.json`; technical details stay in the [evaluation document](EVALUATION_RESULTS.md).
- **System status:** a plain verdict (Ready, Partly available, Not available) and rows for Database, Local AI matching
  (model, pinned version and the check made at startup) and AI skill extraction (Claude, optional: "configured, not
  tested here" or "not configured"). Checks run when the page opens and on Refresh; they never call Claude.

## Visual design (Forest & ivory)

`src/frontend/src/theme.ts` is the single source of colors and typography.

| Element | Value |
|---|---|
| Header / header text / active page indicator | #263E35 / #F5F4E9 / #C5D9A9 |
| Primary (buttons, links) / hover | #376B50 / #2B5942, with white text |
| Page / cards and forms / footer / tint | #F6F5EF / #FFFEFA / #EDEFE6 / #EAF0E3 |
| Text / secondary text | #283A31 / #666E61 |
| Dividers / form-control outlines | #E0E3D6 / #7D8677 |
| Matching approaches | Traditional #64748B, AI-powered #6366F1, Hybrid #0D9488 |

- **Fonts:** Manrope for the app name, headings, statistics and scores; Inter for everything else. Both are bundled
  with the application (no font CDN).
- **Typography:** page headings 30 px (26 px on phones), section headings 20–22 px, sentence-case buttons.
- **Status colors** keep their usual meaning (green, amber, red, blue), adjusted so text meets WCAG AA contrast.
- No logo or decorative graphics.

## Accessibility and quality

- Keyboard navigation with a visible focus outline (forest on light backgrounds, sage in the header), labeled
  controls and semantic table headings.
- Color is never the only signal: labels, values and symbols accompany it.
- Plain-language loading, empty and error states with Retry; no raw exceptions.
- No horizontal page scrolling at 1280, 820 or 390 px; wide tables scroll inside their card.
- Archiving asks for confirmation. No secret inputs exist in the frontend.
