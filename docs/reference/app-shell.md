# App Shell Reference

The app shell is the frame around every signed-in page: the primary navigation, a header and the content area.

The shell is the `MnlAppShell` component in `Menlo.Ui`. Pages don't use it directly: they render inside `AppPage` (`src/api/Menlo.Api/Ui/Shared/AppPage.razor`), which wraps the page in `MnlDocument` and `MnlAppShell` and passes on the `PageContext` the endpoint built. A page's own scripts, under the host's `wwwroot`, go in its `Scripts` parameter, such as `js/budget-rail.js`; `MnlDocument` loads each deferred.

## When the shell shows

| Address | Shell |
| --- | --- |
| `/sign-in`, `/design` | No shell. The page renders inside the document alone (`Bare="true"`). |
| Everything else | The page renders inside the shell. |

The signed-in pages are `/` ([Home](#home)), `/purchases` ([Purchases](purchases.md#the-purchases-page)), `/insights` ([Insights](#insights)) and `/settings` ([Settings](#settings)). Any other address shows a "not found" page inside the shell. Someone who isn't signed in is sent to `/sign-in`; there is no onboarding step.

## Home

`/` answers "Are we OK this month?" for the household, and `/?view={memberId}` for one member. Any other view shows the household. Any signed-in member may open it. It is `HomePage` in `src/api/Menlo.Api/Ui/Home`, and everything that depends on data is in one region, `#home-region`.

- **Header.** The current month in South Africa and the days left in it: "16 days left", "1 day left" or "Last day". Beside them, `MnlPicker` chooses whose month it is: the household first, then the members by name, each with their judgement. Any signed-in member may choose any view. A choice swaps the region and replaces the address, so a reload keeps it and Back leaves Home. The button takes focus after a choice.
- **Banner.** The judgement, in words and in its colour: On plan, Better than plan, Worse than plan or Well worse than plan.
- **Figures.** Expected Net in the judgement's colour, Planned Net, and the difference between them with what caused it: the three largest effects by name, then the rest as one row. An effect in the other direction from the difference has no colour. Amounts are in whole rands, rounded only when shown.
- **Tasks.** `MnlTaskPanel` with what there is for the household to do, whichever view is chosen: one task at a time, or every task with See all. See [Home's tasks](#homes-tasks).

`BudgetViewHandlers.GetOutlookAsync` loads the budget and its payments once, and `ExpectedNet` (`Menlo.Lib.Budget`) works out the figures of the household and of every member from their views. A member's figures use their own payments and their share of what the household still has to come, so the members add up to the household. It reads the stored plan, so a proposal that is switched on or being worked on doesn't change Home. See [Expected Net](../explanations/budget-domain.md#expected-net) for the rules.

Home shows no figures, picker or tasks in two cases:

| When | What it shows |
| --- | --- |
| The year has no budget | "There is no budget for 2026" and a button to the budget page for that year. |
| `Features:Budget` is off | "Budgets are switched off". |

### Home's tasks

Nothing about a task is stored: Home works them out when it opens. The state is in the address, beside the view: `?task={n}` opens a task, counting from 1 (out of range opens the nearest one), and `?all=true` lists them all.

| Kind, in the order of a level | One task for | Its level | Its buttons |
| --- | --- | --- | --- |
| Trigger | Each trigger still expected after its month | Do soon | **It happened** marks it as happened. **Move the date** opens the Triggers section at its row |
| Receipts | Each level, however many receipts it holds | By the date read from the receipt, or the day the photo was taken when no date was read | **Check** opens the receipt, or the receipts page when there are more |
| Statement | Each statement with rows to decide | By the month of its last day, or of the day it was uploaded while its days aren't known | **Finish** opens the statement |
| Suggestion | The newest suggestion of the agent's on each line | By how its line is doing | **See suggestion** opens the Proposals section at its row. **Dismiss** asks first, then dismisses it |
| Line | Each line that is worse than plan and has no suggestion | By how it is doing | **See the line** opens the year grid at its row, with the current month's payments open. Net pay opens its payslip's row |
| Items | All unsorted items of the [purchases](purchases.md#sorting-items-into-products) together | Always When you have time | **Sort** opens the Purchases page |

A receipt counts once it is ready to check or couldn't be read. Receipts and statements of every year are listed; triggers, suggestions and lines are this year's budget's. See [What needs the household](../explanations/budget-domain.md#what-needs-the-household) for the budget's rules.

There are three levels. By month (`TaskAge` in `Menlo.Lib.Home`), a task is **When you have time** in its own month or before it, **Do soon** the month after, and **Problem** from the second month after. By a line (`TaskJudgement`), it is **Problem** when the line is well worse than plan, **Do soon** when it is worse, and **When you have time** otherwise. Tasks are listed by level and then by kind. Within a kind, receipts and statements go oldest month first, and the budget's tasks keep the order the budget rules give. The panel's title says what matters most. A month's name has its year when the month is a year or more away.

**It happened** and **Dismiss** call the budget page's own actions, which answer with a toast and raise `budget-changed`. Home's region listens for that event and loads its own address again, so the figures and the tasks are current, the next task takes the place of the one that is gone, and the panel's title takes focus. A trigger or suggestion that someone else has already dealt with answers with a toast and the same event. While the member works on a proposal, It happened is refused with a toast and nothing changes.

The addresses that open the budget page at a row come from `BudgetLinks`: they open what holds the row and end with the row's id.

Each kind is one small function in `HomeTasks.cs` that turns what a handler reads into `HomeTask` records. `HomeTaskPanel.Of` joins and sorts them, in the order `HomeEndpoints` passes the kinds.

## Insights

`/insights` says how a year is going or went, and why, and `/insights?year={year}` shows that year. It opens this year when it has a covered month, and otherwise the latest year that has one, also for an address with a year that can't be chosen. Whoever may view the budget may open it. It is `InsightsPage` in `src/api/Menlo.Api/Ui/Insights`, and everything is in one region, `#insights-region`.

- **Header.** The months it is based on, such as "January to September", and the choice of year. Each year with a covered month has a dot in its judgement's colour, with the judgement in words. Up to four years are side by side (`MnlSegmented`), and more are in an `MnlPicker`. A choice swaps the region and replaces the address, so a reload keeps it.
- **When it was worked out.** Under the title, such as "Worked out today at 02:14" or "Worked out on 3 October. The last try didn't finish.", with the button **Work it out again**. While a run is going it says "Working it out…" and the button is off. The rest of the page can still be used, and shows the new result when the run is done.
- **Waiting months.** Months with payments that aren't covered don't count. A sentence names them with the accounts whose statements are missing or still have to be finished.
- **Banner.** The conclusion, such as "You kept R 21 871 less than planned", in the judgement's colour. Under it are the judgement in words, the three largest reasons and, for this year, where the year ends at the pace of the last three covered months.
- **Figures.** Recorded Net, Planned Net and the four largest effects.
- **Stories.** `MnlStoryPanel` with what stands out in the year, in three tabs: "Worth thinking about", "Keep an eye on it" and "Going well". The first ten of a tab are shown one at a time, the largest effect first, and See all lists every one. What belongs together is one story, with the rest of it under "What goes with it". What the model wrote about a story takes the place of the simple sentences, with its guesses under "Possible reasons". What it noticed itself has the label "Menlo noticed", no amount, and comes last on "Keep an eye on it". A line under the panel says so when the year is compared with inflation of an earlier year, or when Menlo has no figure for inflation, with a link to [Settings](global-variables.md#in-settings).

| Parameter | Value |
| --- | --- |
| `year` | The year |
| `tab` | `thinking`, `watching` or `well`. Without it, or with another value, the first tab that has something opens |
| `item` | The position of the open story, from 1 |
| `all` | `true` lists every story of the tab |

**Got it** on a story of the first two tabs puts it away for the household, and the next one opens. The toast has an Undo button. See all ends with what was put away and by whom, each with **Bring back**. After any of these the panel's title has focus, so that a second Enter doesn't put away a story nobody read. A story about a line with an open suggestion links to it on the budget page.

**See the figures** on a story opens one line over the years: the story's line, or the one with the largest effect when it is about more. A story about a merchant, a member's income or all costs links to that year's budget instead.

| Address | Does |
| --- | --- |
| `POST /insights/{year}/put-away` with `key` | Puts the story away |
| `POST /insights/{year}/bring-back` with `key` | Brings it back |
| `POST /insights/{year}/runs` | Works the year out again in the background, or joins the run that is going. It answers at once with `#insights-run`, or redirects to the year without htmx |
| `GET /insights/runs/latest?year={year}` | Answers 204 while a run is going, and then with `#insights-run` and the event `insights-worked-out` |

While a run is going, `#insights-run` asks the last address every 5 seconds. `#insights-region` listens for the event and loads the page's own address again.

The first two take the `tab`, `item` and `all` of the page and answer with `#insights-stories`, or redirect to the page without htmx. Sending either of them twice changes nothing more. A key that isn't one of the year's stories changes nothing, and a toast says that it has changed.

The links in the panel swap only `#insights-stories` and replace the address. Choosing another year starts at its first tab again.

With no covered month it shows a message and a link to the statements. The banner, the years' dots and the stories are from the result that the last run kept. A year with no kept result is worked out while the page opens, by `YearVerdict` and `InsightFinder`. `InsightsReader` reads both, with what was put away and the open suggestions, which are always current, as the months that wait for a statement are. `InsightsStories` puts the stories in the panel. `LineOverYears` follows one line, and is always worked out while its page opens. See [When Insights is worked out](../explanations/budget-domain.md#when-insights-is-worked-out), [The year's verdict](../explanations/budget-domain.md#the-years-verdict) and [What stands out in a year](../explanations/budget-domain.md#what-stands-out-in-a-year) for the rules.

### A line over the years

`GET /insights/lines/{lineId}` (`LineFiguresPage`) shows a line over every year it has. The ID of any year's line gives the same page, and an unknown one the not-found page.

- **Chart** (`MnlLineChart`). The last five years, what was recorded as a line and the plan dashed, with a gap where a month isn't covered. A mark on each change in the plan with a known cause, listed beside it, such as "March 2028: yearly change of 7%".
- **Figures.** What the line comes to a month, the change on the year before and inflation. What isn't known is left out.
- **All months in a table**, closed until it is opened.
- **Links** to the other lines of its category, and to the line on the budget page.

**Back to Insights** goes to the address in `from`, which each link to the page passes along. Only an address of `/insights` counts, and otherwise it goes to Insights as it opens.

## Settings

`/settings` opens the first section of Settings. Each section is a page at its own address, inside `MnlSettingsLayout`, which lists the sections and marks the open one. `SettingsSections` (`src/api/Menlo.Api/Ui/Settings`) holds the list. Settings works with `Features:Budget` on or off.

| Section | Address |
| --- | --- |
| Global variables | `/settings/global-variables`. See [Global variables](global-variables.md#in-settings) |

## Layout

```mermaid
flowchart LR
    subgraph Shell[MnlAppShell]
        Nav[Primary navigation]
        subgraph Column[ ]
            Header[Header: theme toggle, avatar menu]
            Content[main: the page]
        end
    end
    Nav --- Column
```

- **Navigation.** One `<nav>` that CSS lays out two ways:
  - Below 64rem wide, a tab bar fixed to the bottom of the screen, without the pinned items.
  - From 64rem up, a sidebar on the left with the Menlo name, and the pinned items at its bottom.
- **Header.** The theme toggle and the signed-in person's avatar (their initials). The avatar is the trigger of a menu (`MnlMenu`, labelled "Menu for {name}") that shows who is signed in and holds the content the page passes in `UserMenu`. `AppPage` passes the sign-out form. Below 64rem the menu is a drawer on the right, as tall as the screen, that also holds every navigation item: the pinned ones stay at the bottom while the others scroll above them.
- **Content area.** A `<main>` element with the page width capped and padded. It leaves space at the bottom on small screens so the tab bar doesn't cover content.

## Navigation items

`PageContext.From` builds the list of `MnlNavItem`s for the request (`PageContext.NavItemsFor`):

| Label | Address | Icon |
| --- | --- | --- |
| Home | `/` | `House` |
| Budgets | `/budgets` | `Wallet` (only while `Features:Budget` is on), with a count badge |
| Purchases | `/purchases` | `ShoppingBasket` (only while `Features:Budget` is on) |
| Insights | `/insights` | `TrendingUp` (only while `Features:Budget` is on) |

`PageContext.PinnedNavItems` holds the items kept at the bottom of the menu:

| Label | Address | Icon |
| --- | --- | --- |
| Settings | `/settings` | `Settings` |

An `MnlNavItem` has a label, an address and an `MnlIconName`, and optionally a badge: content for a pill after the label (`Badge`) and attributes for its element (`BadgeAttributes`), so a host can keep it up to date. The badge hides itself while it has nothing inside. The Budgets item's badge holds the count of receipts waiting to be checked and statements with rows to decide, and its attributes make it listen for the `count` event of the receipts stream (see [The pages](receipts-api.md#the-pages)). An endpoint filter on the UI routes counts them once per page request and keeps the count for the page's context; if it can't be read, the badge is empty. An item is current when the request path matches its address: exactly for `/`, and the address or any path under it for the others. The current item is highlighted and has `aria-current="page"`.

`Features:Budget` hides the Budgets, Purchases and Insights items while it is off, and `/budgets`, `/purchases` and `/insights` then show the "not found" page. While it is on, `/budgets` is the budget page (see [Budget Domain](../explanations/budget-domain.md)).

Links are boosted by htmx: clicking one fetches the page and swaps the body without reloading the document.

## Page context

`PageContext.From(HttpContext)` gives every page:

| Property | What it is |
| --- | --- |
| `CurrentPath` | The request path, for the current navigation item. |
| `UserName` | The signed-in person's display name, or null. |
| `Toasts` | Toasts carried over a redirect by `Flash`. Reading them clears them. |
| `NavItems` | The navigation items, with the count of receipts and statements on Budgets. |
| `LiveReceipts` | Whether the page listens for receipt changes over server-sent events: on while `Features:Budget` is. `AppPage` then loads the SSE extension and wraps the shell in the connection. |

## Theme

The theme toggle switches between light (Catppuccin Latte) and dark (Catppuccin Mocha). See [Design System](design-system.md#theme).

## Toasts

A toast is a short message that confirms an action and disappears after five seconds, for example "Goal created." At most three show at once. The server sends one in two ways:

- With the response, as an event: `new HxResponse().Toast("Category created.")`.
- Across a redirect: `Flash.Set(context, "Goal created.")`, shown by the next page.

## Panels

The document has a panel host (`#mnl-panel-host`) after the shell. A form or confirmation opens by swapping an `MnlPanel` fragment into it. See [How to add a page](../guides/ui-page-howto.md#add-a-form-in-a-panel).

## Signing out

Sign out is in the avatar menu: a form that posts to `/auth/logout`, with `hx-boost="false"` because the response redirects to Microsoft. The submit button has `data-testid="sign-out-button"`.

## Accessibility

- The navigation is a `<nav>` labelled "Primary navigation". The page is in `<main>`.
- The header is a `<header>` element. The theme button is labelled "Switch between light and dark mode".
- The avatar menu is a native popover: the trigger is a button reached with Tab, Enter or Space opens it, Tab moves into it, and Escape or a click outside closes it. As a drawer it also has a "Close menu" button. Escape returns focus to the trigger.
- Links and buttons have a visible focus ring, and transitions are off when the system asks for reduced motion.
- Panels are native `<dialog>` elements, so the browser traps focus and closes them on Escape.
- A "Skip to main content" link is the first focusable element. It stays out of sight until it has focus, and activating it moves focus to `<main>`.
