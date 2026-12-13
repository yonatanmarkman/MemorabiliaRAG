# MemorabiliaRAG

Ask questions about a personal autograph collection in plain English and get answers based on the actual items. It is built over a real collection of 524 signed items (CDs, photos, memorabilia) and comes with a console app and a web API.

Example: asking "What items do I have signed by Metallica?" returns only items found in the collection, plus the sources the answer relied on.

The project is a hands-on exercise in embeddings, hybrid search, reranking and LLM-based answers (the pattern known as Retrieval-Augmented Generation, or RAG).

## How it works

Question → counting or filtering question? → if not: find candidates → rerank → answer

1. **Load.** The spreadsheet is read directly, with no export step.
2. **Embed.** Each item's text is turned into a vector (a list of numbers that captures its meaning) using OpenAI's text-embedding-3-small. Items are sent in batches and the results are cached in `embeddings_cache.json`, so this happens once.
3. **Find candidates.** Hybrid search combines similarity of meaning (70%) with exact keyword matching (30%) and returns up to 20 candidates. A minimum score filters out unrelated questions. Compound questions such as "Accept or UDO" are split and searched separately.
4. **Rerank.** An LLM (gpt-5.6-luna) reviews all candidates in a single call and drops the ones that only look similar, such as a magazine called "Metal Hammer" turning up for a Metallica question. Up to 10 are kept.
5. **Answer.** The same model writes the answer from those items only. It is told to say it does not know when the collection does not cover the question, and to list the sources it used.

Questions that ask for a count, the oldest or newest item, or the items obtained in a given year skip the steps above. Simple rules recognize them, and plain code filters the items and computes the answer, so there is no model call and the numbers are exact. Every answer repeats how the question was interpreted, so a misreading is visible. Questions with several parts ("or" / "and") are refused with a message, not guessed.

Every other question takes about 3 seconds. Measured over 27 requests to three different questions on one machine, the median was 3.0 s and the slowest 5.0 s. Roughly 8% of the time is candidate search (0.25 s), 33% is reranking (1.0 s) and 55% is writing the answer (1.7 s). Candidate search includes one call to OpenAI to embed the question, which causes the occasional spike. This is a small local measurement, not a benchmark.

The solution has three projects: a core project with all the logic, a console app, and a web API (/health, /items, /items/{id}, /ask). The console app and the API are thin wrappers around the core.

## Setup

1. Create `appsettings.json` in the Console and Api project folders with your OpenAI API key under an OpenAI section. Keep it out of version control.
2. Run the console app once to build `embeddings_cache.json`.
3. Run the API. It needs the cache file and does not build one itself.
4. After changing the item model or the spreadsheet, delete the cache file and rebuild it. Nothing detects stale data automatically.

## Key decisions

- **Batching.** 524 items are embedded in 6 calls instead of 524, and all candidates are reranked in one call instead of 20.
- **One shared cache, built by the console app.** A web server should not make slow, paid API calls as a side effect of starting up.
- **A threshold based on data, not guesswork.** Unrelated text scored about 0.2 to 0.3 and relevant text started around 0.41, so the cutoff is 0.4. That calibration used similarity alone. The 70/30 weighting and the combined cutoff were carried over and have not been tuned separately.
- **Rules where they are enough, LLM where judgment is needed.** Splitting compound questions is rule-based. Reranking and answering use the LLM.
- **Code computes, models interpret.** Counts and ordering are calculated by code, so a model cannot invent the numbers.
- **Swappable reranker.** It sits behind an interface, so a faster local model could replace the LLM. If the model returns malformed output, the pipeline falls back to the unreranked order and shows a warning. Network and authentication errors are not hidden.
- **Model names are settings, not code.** OpenAI retires models on a schedule (the previous gpt-4o-mini shuts down in January 2027), so switching to a newer model should not need a code change.

## Known limitations

- **Facts that are not in the data cannot be found.** "Which items were signed by Burton C. Bell?" fails because no item records that. Fixing it needs richer data or an outside lookup.
- **Counting and ordering are limited.** Counts, oldest or newest, and lists by year obtained are exact, but only by year (order within a year is not available), and a band or item type is matched as exact words in the text, with no filtering of lookalikes. Questions with several parts are refused. Questions about signing dates cannot be answered because they are not stored.
- **No separate fields for band, tour or signature condition.** They live in free text, and condition is rarely recorded (a smudged signature is noted for 1 of 51 Drowning Pool items). A missing note does not mean the problem is absent.
- **Signing dates are not stored.** The spreadsheet's date column holds true signing dates only for meet-and-greet items. For purchases it holds the year the item was acquired, so the model stores it as the date obtained.
- **Cited sources are self-reported.** The model lists the sources it says it used, and that list is not independently checked.
- **The reranker can only remove candidates,** never add ones that retrieval missed.
- **Results are not fully repeatable.** The current model does not accept a temperature setting, so the same question can be reranked or worded slightly differently between runs.

## Problems found and fixed

- Keyword matching treated "Steelfactory" as a match for "factory". It now matches whole words.
- One matching word gave a high score ("Primal Fear" for "Fear Factory"). A bonus for matching the full phrase fixed it.
- Lookalike names flooded the results ("Metal Hammer" for Metallica). Source citation, keyword scoring and reranking address it in layers.
- "Accept or UDO" returned nothing, because one vector for two bands sits close to neither. The question is now split into sub-queries.
- Words found in nearly every item (such as "signed") diluted the similarity search. They are removed before embedding.
- Unrelated questions still returned results. A minimum score now filters them out.
- The date column was mislabelled, so the system claimed items were "signed in 2024" when they were only obtained then. The fields were renamed and the cache rebuilt. Lesson: check what a data column really means before building on its name.
- Renaming a cached field silently emptied it, because old cache files no longer matched. Rebuild the cache after model changes.
- The console app dropped multi-line input. It now trims input and asks again.
- Questions such as "Items obtained in 2023 by Drowning Pool" went through similarity search, which returns at most 10 items and could miss some without saying so. Questions with an obtained-year filter now use the exact route and list every match.

## What this is not

- **Not an AI agent.** The steps are fixed in code, and the model never chooses what to do next.
- **RAG is not strictly required at this size.** The whole dataset could fit in a single prompt. The benefits here are a constant cost per question, a reusable index, and room to grow.

## Roadmap

Done: a first version of counting, ordering and year-filter questions, using rules and exact computation.

1. **Structured fields for band, item type, tour or event, and signature condition,** so counts and filters no longer depend on matching words in free text.
2. **A real vector store,** since the in-memory list does not scale.
3. **Outside lookups** for facts missing from the data, such as band lineups via MusicBrainz.
4. **An automated check** that answers are supported by the sources they cite.
5. **Conversation memory,** so follow-ups like "how many of them..." work.

Also considered: streaming answers, a local reranking model, automatic cache invalidation, and API hardening (retries, structured errors).

Longer term, the idea is to generalize this to any kind of collectible, with flexible fields per collection type, lookup sources per category, and multiple users. That is a multi-month effort and has not been started.
