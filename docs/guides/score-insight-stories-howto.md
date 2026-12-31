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

Read the facts first, then the whole text: title, sentence, meaning, possible causes and things to consider. Give each question a score from 1 to 5.

| Question | 1 | 3 | 5 |
|---|---|---|---|
| **Is it true to the facts?** | It says something the facts contradict, or ties a figure to the wrong thing or time | Nothing is wrong, but a sentence can be misread | Every statement follows from the facts, and a guess is only under possible causes |
| **Does it explain?** | It is a list of figures | It says a little of what they mean | It says what is behind it, how much that matters, or what it means for the household |
| **Does it help to think about the cost?** | The things to consider have nothing to do with it, or can't be done | They fit, but would fit any cost | They fit this cost, and a household could do them this month |
| **Is it short, plain and kind?** | It is hard to follow, or blames somebody | It is clear, with stiff or needless words | It reads as a friend would say it, and blames nobody |

The text's score is the average of the four. **A text that isn't true never scores more than 2**, whatever the average is: a household can't see that a well-written sentence is wrong. That counts for each of these:

- a figure with the wrong thing, such as a yearly total called a monthly cost,
- a figure with the wrong time, such as this year's amount in a sentence about last year,
- a cause told as a fact when the facts don't name it,
- a conclusion that the facts don't support, such as "you spend more than you earn" when only the growth is known.

A story that is going well has little to explain. Score "Does it explain?" on whether it says why it is good news.

## Examples

The facts: *Laundry soap rose faster than inflation. It costs R 900 a month, R 150 more than a year ago. That is 20%, and inflation was 5%. Inflation explains R 38 a month of that rise, and doesn't explain the other R 112. That adds up to R 1 350 more so far in 2028.*

| Score | The text | Why |
|---|---|---|
| **5** | *Laundry soap costs more than prices alone explain.* It is up by R 150 a month to R 900. Higher prices explain only R 38 of that, so most of it comes from buying more or buying something else. Consider: comparing the brand and the pack size with last year's. | True, says what is behind it, and the idea fits |
| **4** | *Laundry soap rose faster than inflation.* It costs R 900 a month, R 150 more than a year ago. Inflation doesn't explain most of that. Consider: looking for a cheaper brand. | True and clear, but it explains little |
| **3** | *Laundry soap is up 20%.* It costs R 900 a month and inflation was 5%. This means that the household pays more for laundry soap than before. Consider: reviewing the budget. | True, but it only repeats the figures, and the idea fits any cost |
| **2** | *Laundry soap rose by R 1 350 a month.* It costs R 900 a month now. Consider: comparing brands. | The rest is good, but R 1 350 is for the whole year so far |
| **1** | *Soap costs of R 900 grew 5% in 2027.* This reduces the savings for 2028. Consider: planning. | Wrong figures, a conclusion from nowhere and no help |

## Decide whether the texts are good enough

- At least 80% of the stories are shown.
- The average of the shown texts is 4 or more.
- No shown text scores below 3.

Each story is written 3 times, because one lucky text proves nothing. Change one thing at a time, keep it only when the average goes up and no text drops below 3 because of it, and raise `StoryWriter.PromptVersion` with what you merge.
