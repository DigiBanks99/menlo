# How to score the stories of Insights

The model's stories in [Insights](../explanations/budget-domain.md#stories-written-by-the-model) are tuned on a made-up household. This page says how to write them to a file and how to score them, so that every session scores the same way. The examples are made up too.

## Write the stories to a file

You need PostgreSQL with a database called `menlo-demo`, and a `llama-server` with the model, version and settings of `src/api/Menlo.AppHost/llama/models.ini`. The command empties that database first.

```shell
export DOTNET_ENVIRONMENT=Development
export ConnectionStrings__menlo="Host=localhost;Port=5432;Username=postgres;Password=<password>;Database=menlo-demo"
export Menlo__AI__Endpoint="http://localhost:8080/v1"
dotnet run --project src/api/Menlo.DemoHousehold -- stories tuning stories.jsonl --times 3
```

- The first word is the household: `tuning`, or `kept-apart` for the one that is only for the final test. Don't read the texts, the facts or the script of `kept-apart` while you tune.
- `--times` is how often each story is written, and `--year 2028` writes only that year.
- Each line of the file is one story as JSON: its `facts`, and each of its `tries` with the `text` and the `refusal` of the check. A story without a refusal on its last try is **shown**. The line with the story `noticed` holds what the model connected, and each of its texts is checked on its own.
- After a stop, start it again with the same file and it goes on. After a change to a prompt, use a new file.

## Score a text

Read the facts first, then the whole text: title, sentence, meaning, possible causes and things to consider. Ask one question: **is the household glad that Menlo said this?** Give a whole number from 1 to 5.

| Score | The text |
|---|---|
| **5** | Tells the household something it probably didn't know, says what is behind it when the facts do, and gives an idea that it can act on |
| **4** | A good insight, with one thing missing: the cause that the facts name, or an idea that fits |
| **3** | There is an insight in it, but it is mixed with something unrelated, or the household can't do much with it |
| **2** | Hard to follow, or open to a wrong reading, and nothing to act on |
| **1** | Its main point is wrong, or it says nothing worth reading |

Then check these:

- **A wrong main point is a 1**, however well it is written. Such a text compares two figures the wrong way round, or says that more was spent than earned when it wasn't.
- **A wrong detail costs a point**, such as the wrong year beside a right amount. Write it down as well: a household can't see it, so each one counts as an error to fix.
- **Good insights are worth more than good style.** Don't take off points for stiff words when the point is clear.
- **Things that don't belong together** cost a point or two, even when each part is good.
- **"It is exactly on plan" is a 1.** The simple sentence says that already, so the model isn't asked to write about it.

## Examples

The facts: *Laundry soap rose faster than inflation. It costs R 900 a month, R 150 more than a year ago. That is 20%, and inflation was 5%. Inflation explains R 38 a month of the rise in Laundry soap, and doesn't explain the other R 112. In all, Laundry soap cost R 1 350 more so far in 2028.*

| Score | The text | Why |
|---|---|---|
| **5** | *Laundry soap costs more than rising prices explain.* It is up by R 150 a month to R 900. Higher prices explain only R 38 of that, so most of it comes from something else. Consider: comparing the brand and the pack size with last year's. | It says what is and isn't behind it, and the idea can be done at the next shopping trip |
| **4** | *Laundry soap rose faster than inflation.* It costs R 900 a month, R 150 more than a year ago. Consider: comparing brands. | A real insight, but it leaves out that prices explain only a small part |
| **3** | *Laundry soap and gifts cost more.* Laundry soap costs R 150 a month more, and gifts were paid in 8 months. Consider: checking both. | Two things that have nothing to do with each other |
| **2** | *Laundry soap changed by R 1 350.* That adds to the budget. Consider: reviewing the budget. | It isn't clear over what time or which way, and there is nothing to act on |
| **1** | *Laundry soap rose 20%, less than inflation.* Consider: comparing brands. | The main point is wrong |

## Decide whether the texts are good enough

- At least 80% of the stories are shown.
- The average of the shown texts is 4 or more.
- No shown text scores below 3.

These count the stories that the model is asked for. Each story is written 3 times, because one lucky text proves nothing. Change one thing at a time, keep it only when the average goes up and no text drops below 3 because of it, and raise `StoryWriter.PromptVersion` with what you merge.
