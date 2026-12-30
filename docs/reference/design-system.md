# Design System Reference

The design system is the `Menlo.Ui` library (`src/ui/Menlo.Ui`): tokens, components, layouts and charts. Pages are built from it. It has no dependency on the rest of Menlo.

To see every component with its variants and markup, run the app and open `/design`. The gallery is mapped in Development, or anywhere `Features:DesignGallery` is `true`, and needs no sign-in.

## Tokens

Every colour, size and shadow is a CSS custom property in `wwwroot/css/tokens.css`. There are two tiers:

| Tier | Example | Use |
| --- | --- | --- |
| Palette | `--ctp-pink`, `--ctp-base` | The 26 [Catppuccin](https://catppuccin.com) colours: Latte in light mode, Mocha in dark. Use one only to define a role. |
| Role | `--mnl-surface`, `--mnl-text`, `--mnl-accent` | What components use. A role says what a colour is for, so it stays right in both themes. |

| Group | Tokens |
| --- | --- |
| Surfaces | `--mnl-bg`, `--mnl-surface`, `--mnl-surface-alt`, `--mnl-surface-muted`, `--mnl-border`, `--mnl-border-subtle` |
| Text | `--mnl-text`, `--mnl-subtext`, `--mnl-on-accent` |
| Accent and status | `--mnl-accent`, `--mnl-accent-strong`, `--mnl-success`, `--mnl-warning`, `--mnl-error`, `--mnl-info`, each with a `-soft` tint; `--mnl-success-text`, `--mnl-warning-text`, `--mnl-error-text`, `--mnl-info-text`; `--mnl-gradient`, and `--mnl-gradient-success`, `-info`, `-warning` and `-error` |
| Charts | `--mnl-chart-1` to `--mnl-chart-8` |
| Type | `--mnl-font`, `--mnl-text-xs` to `--mnl-text-5xl`, `--mnl-weight-*`, `--mnl-leading-*` |
| Spacing | `--mnl-space-1` to `--mnl-space-16`, a 4px scale |
| Shape | `--mnl-radius-sm` to `--mnl-radius-full`, `--mnl-border-width` (2px, on controls and frames), `--mnl-shadow-sm`, `--mnl-shadow-md`, `--mnl-shadow-raised` (controls and cards), `--mnl-focus-ring` |

### Status colours and status text

`--mnl-success`, `--mnl-warning`, `--mnl-error` and `--mnl-info` are for fills, dots and borders. Text in a status colour uses the `-text` token of the same status, which keeps the hue and has a contrast of at least 4.5:1 on `--mnl-surface`, `--mnl-bg` and `--mnl-surface-alt`, on its own soft tint and on the accent's. `TokenContrastTests` works this out for both themes. On a page with darker cells, put the tint on `--mnl-surface`, as the budget grid's actuals do.

### Theme

The theme follows the operating system until someone uses the toggle. The choice is saved in `localStorage` under `menlo.theme`. `theme-init.js` sets `data-theme="light"` or `"dark"` on `<html>` before the first paint, and each palette colour is defined once with `light-dark(latte, mocha)`.

## Components

Components are `Mnl*.razor` files. Each has its styles beside it in a `.razor.css` file, its parameters documented in the file, and an example in the gallery.

Every component passes attributes it doesn't declare to its root element, so `id`, `data-testid`, `aria-*` and `hx-*` attributes work on all of them, and a `class` is added to the component's own.

### Layout

| Component | Use it to |
| --- | --- |
| `MnlStack` | Space children in a column. The default way to space things vertically. |
| `MnlCluster` | Lay children out in a row that wraps: buttons, a title beside a badge. |
| `MnlGrid` | Lay out equal columns that collapse to one on small screens. |
| `MnlSplit` | Put two regions side by side on wide screens and stack them on narrow ones. |
| `MnlSettingsLayout` | Lay out a settings page: links to its sections, with the open one marked, beside the content on wide screens and above it on narrow ones. Each section is a page at its own address. |
| `MnlAppShell` | Frame a signed-in page with navigation and a header. See [App Shell](app-shell.md). |
| `MnlDocument` | Render the HTML document: head, stylesheets, scripts and body. |

### Text

| Component | Use it for |
| --- | --- |
| `MnlHeading` | A heading. `Level` sets the element (h1 to h4); `Size` sets how big it looks, and `Tone` its colour. |
| `MnlText` | Body text with a size, tone and weight. |
| `MnlEyebrow` | A small uppercase line above a heading. |
| `MnlIcon` | An icon from `MnlIconName` ([Lucide](https://lucide.dev), inlined as SVG). |

### Actions and labels

| Component | Use it for |
| --- | --- |
| `MnlButton` | An action. With `Href` it renders a link, for navigation. Variants: `Primary`, `Secondary`, `Ghost`, `Destructive`. |
| `MnlBadge` | A solid pill for a status: Active, On track. |
| `MnlTag` | A soft tint for a label that isn't a status: a flow, an attribution, a count. |
| `MnlDot` | A small dot in the colour of a tone, beside the text that says what it means. It is hidden from screen readers. |
| `MnlIconChip` | An icon in a soft round fill, before the text it belongs to. `Tone` colours it. It is hidden from screen readers. |
| `MnlAvatar` | A person, shown as their initials. |
| `MnlSegmented` | Mutually exclusive views, such as Yearly and Monthly. One joined, pill-shaped group that never wraps: it scrolls sideways inside its frame. A choice can have a dot in the colour of a status (`Dot`), with its meaning for a screen reader (`DotLabel`). |
| `MnlThemeToggle` | The light and dark switch. |

### Surfaces and feedback

| Component | Use it for |
| --- | --- |
| `MnlCard` | A raised surface that groups content, with optional header and footer. |
| `MnlPageHeader` | The gradient banner at the top of a page. With a `Tone` the gradient starts from that status' colour. Its dark text is readable up to the purple end, on a phone too. |
| `MnlPanel` | A modal for a focused task: a form or a confirmation. |
| `MnlAlert` | A message that stays on the page. |
| `MnlToastRegion` | Where toasts appear. `MnlDocument` renders it. |
| `MnlToast` | One toast. Render it yourself only for one with an `Action`, such as Undo: next to the fragment in an element with `hx-swap-oob="@MnlToastRegion.Append"`, with `data-mnl-toast-dismiss` on the action. A toast with focus in it stays. |
| `MnlEmptyState` | What a list shows when it has nothing in it. |
| `MnlListItem` | A row with optional leading and trailing content. `Tone` adds a soft wash of that colour from the left. |
| `MnlTaskPanel` | What there is to do (`MnlTask`), in the order the page gives it: one task at a time with the rest beside it, or with `ShowAll` every task in a row, or `DoneMessage` when there is nothing. The panel keeps no state: `Current` is the open task's position, and `TaskHref` and `AllHref` give the addresses. `Buttons` holds a task's buttons, and `LinkAttributes` adds attributes such as `hx-*` to the panel's own links. `FocusTitle` puts focus on the title when the panel arrives: set it only after a task was done, because the button that had focus is gone. On the panel's own links focus stays on the control that was used. |
| `MnlStoryPanel` | What there is to say about something, in tabs (`MnlStoryTab`) that are links with `aria-current`. Each tab has stories (`MnlStory`): a title, a sentence and, when given, an effect, the parts it is made of as bars, what it means, guesses at why (`PossibleReasons`, under "Possible reasons"), what goes with it (`Others`) and what to consider. `Label` says where a story comes from, on the open story and in the list. `Buttons` gives each its buttons, `Link` a link in the story, and `More` the page that says more: a button on the open story and a link on its title in the list. The first ten are shown one at a time with the rest beside it, and `ShowAll` lists every one, ending with the ones in `PutAway` and their `PutAwayButtons`. After a button was used, set `FocusTitle`. It keeps no state: `Current` is the open story's position, `StoryHref` and `AllHref` give the addresses, and `LinkAttributes` adds attributes such as `hx-*` to every link. `EmptyTitle` and `EmptyMessage` show when the tab has no stories. |
| `MnlStepMarks`, `MnlStepList` | Where someone is in a row of things (`MnlStep`): the marks with "2 of 5" above the open one, and the list beside it. `MnlTaskPanel` and `MnlStoryPanel` are built from them. |
| `MnlDisclosure` | A row that expands, built on `<details>`. |
| `MnlMenu` | A drop-down opened from a trigger, such as the avatar. Built on the native `popover` attribute, so it needs no script: Enter or Space opens it, Escape or a click outside closes it and Escape returns focus to the trigger. `Id` (unique), `Label` (the accessible name), `Trigger` and `ChildContent` hold what it shows. With `LabelsTrigger` off, the trigger's own text names it. With `Drawer` it opens below 64rem as a drawer down the right-hand side, as tall as the screen, with a close button. |
| `MnlPicker` | Choosing one thing from a short list: a pill button that opens a menu of links, built on `MnlMenu`. `ValueTemplate` is how the chosen item looks on the button and `ItemTemplate` how each item looks in the menu; the page that writes them styles their markup. `Href` gives an item's address, and `ItemAttributes` and `ButtonAttributes` pass attributes such as `hx-*` and `data-testid` on. A long list scrolls inside the menu, a long name wraps, and the menu stays inside the screen. |
| `MnlPhotos` | Pictures to look at closely: a tap shows one full screen, with no script (CSS `:target`), and Back closes it. Give it a unique `Id`. |
| `MnlStat` | One headline figure with its label and trend. `Tone` colours the figure alone. |
| `MnlFigureList` | A few names with their amounts (`MnlFigure`), lined up, with an optional `Title`. `Tone` colours the amounts, and a row can have its own. With no rows only the title shows. |
| `MnlProgress` | How much of something is used, 0 to 100. |

### Forms

| Component | Use it for |
| --- | --- |
| `MnlFormField` | A control's label, hint and error message. |
| `MnlInput` | A single-line text, number or search input. |
| `MnlSelect` | A dropdown. Choices are `MnlOption` values. |
| `MnlAmountInput` | A money input with a currency symbol. |
| `MnlCheckbox` | A checkbox, or a switch with `Switch`. |
| `MnlFormLayout` | A form's frame: title, fields and actions. |

### Charts

Charts are SVG rendered on the server, coloured by the chart tokens. Hovering a mark shows its value.

| Component | Use it for |
| --- | --- |
| `MnlBarChart` | Comparing amounts across categories. Several series draw grouped bars. |
| `MnlLineChart` | Amounts over time. A category without a value is a gap, and `Marks` (`MnlChartMark`) point out categories. For many categories set `IsLong`, which leaves out the dots and keeps the labels readable on a phone, and give `AxisLabels`. |
| `MnlDonutChart` | Parts of a whole, six slices or fewer. |
| `MnlRadialChart` | One headline percentage. |

Data is `MnlChartSeries` (a name and one value per category, and `IsDashed` for a quiet line such as a plan) or `MnlChartSlice` (a label and a value).

## Utilities

| Class | What it does |
| --- | --- |
| `MoneyFormat` | Formats amounts (`R 12 000.00`); `Rand` shows an amount of rand as the budget does, with a minus before the R (`−R 7 086.00`), and `WholeRand` the same without cents, for reading at a glance (`−R 600`); it also parses what a person typed, accepting spaces and a decimal comma. |
| `Css` | Joins class names and turns enum values into `data-*` attribute values. |
| `ChartMath` | Axis ticks, scaling and shares for the charts. |
| `MnlAssets` | Addresses of the library's static files, with a version suffix. |

## Client behaviour

`wwwroot/js/menlo.js` adds behaviour through attributes:

| Attribute | Behaviour |
| --- | --- |
| `data-mnl-theme-toggle` | Switches and remembers the theme. |
| `data-mnl-panel` (on a `<dialog>`) | Opened when it arrives in the page; removed when it closes. |
| `data-mnl-close` | Closes the panel it is in. |
| `data-mnl-rows` and its `-list`, `-template`, `-add`, `-remove`, `-value`, `-total` parts | Repeated form rows with a running total. |

It also adds the anti-forgery header to htmx requests, shows the `mnl:toast` event as a toast, closes the open panel on `mnl:close-panel`, and sends the browser to `/sign-in` when a fragment request returns 401.

## Vendored files

`wwwroot/vendor` holds htmx and its server-sent events extension; `wwwroot/fonts` holds Nunito Sans. Versions, sources and licences are in `wwwroot/vendor/README.md`. To update one, replace the file and the version in that README.

## Adding to the design system

1. Add `MnlThing.razor` and `MnlThing.razor.css` under `Components/`, inheriting `MnlComponent`.
2. Use role tokens for every colour and size. Add a token before adding a literal value.
3. Add an example to the gallery, with the markup that produces it.
4. Add a test under `src/ui/Menlo.Ui.Tests`.

The `menlo-ui-components` skill in `.claude/skills` has the full rules.
