# npc-eval: can a small model write NPC small talk? (issue 2343)

Python 3.11, standard library only. Talks to any OpenAI-compatible server (llama.cpp `llama-server`, LM Studio).

## What it measures

- **lang**: 20 character sheets (`sheets.json`: 8 de, 8 fr, 4 it, 2 Swiss German) each greet the player. Checked: JSON parses,
  exactly 3 options, line <= 25 words, option <= 10 words, nothing empty, language correct (`langdetect.py`), `_en` fields English.
- **chatter**: 3 pairs of NPCs (groups in `sheets.json`) write 4-6 alternating lines.
- **facts**: 10 fictional news facts (`facts.json`); the matching NPC must keep every number, date, time and name
  (`factcheck.py`; numbers "14.30 Uhr" = "14:30", "3,5" = 3.5, "1'200" = 1200, accents and "Sankt/St." folded).
  Reported as ok / missing / invented.
- **speed**: streamed turns at concurrency 1, 3, 9 (`--speed-runs` each), time to first content token, full turn, tokens/s;
  plus a cold turn 1 vs turn 2 on the same system prompt to see the prefix cache (`cache_n` / `prompt_n` when the server sends `timings`).

Modes (`--lang`): `native` = NPC speaks its region's language, schema with `_en` fields; `english` = every NPC speaks English,
schema `{line, question, options:[{text}]}`. Default `both`; `--thinking on|off|both` (off sends
`chat_template_kwargs.enable_thinking=false`). The system message (sheet + place) is identical for every turn of one NPC; only the
user message changes.

## Run

```
python tools/npc-eval/eval.py --self-test                    # checker + detector unit checks, no HTTP
python tools/npc-eval/eval.py --dry-run --label dry          # writes prompts.md, no HTTP
python tools/npc-eval/eval.py --label raon-q4                # llama-server on :8080, model raon-1-nano
python tools/npc-eval/eval.py --url http://localhost:1234/v1 --model qwen3-4b --label qwen3-4b   # LM Studio
python tools/npc-eval/eval.py --label quick --tests lang,facts --thinking off --lang native --workers 4
```

Other flags: `--temperature 0.1 --presence-penalty 1.5` (model-card chat settings), `--runs N`, `--timeout 120`.
Errors (HTTP, timeout) are recorded, not fatal; Ctrl+C writes what it has.

## Output: `test_output/npc-eval/<label>/`

- `report.md`: tables per variant (`native/think-on`, `english/think-off`, ...) side by side: parse rate, shape-ok rate,
  wrong-language rate (per NPC language), fact ok/missing/invented, latency p50/p90 per concurrency, prefix cache.
- `samples.md`: every generated turn next to its sheet, with a blank "Grade 1-5" column for a native speaker.
- `results.json`: everything raw, including full responses. `prompts.md`: from `--dry-run`.

## Reading it

Parse and shape should be ~100% (the schema forces it; less means the server ignores `response_format` or thinking breaks the
grammar). "Wrong language" is a stopword heuristic: short lines come out `unknown`, not wrong; trust the native grader for
quality. `missing` in facts = the model dropped or altered a number/name; `invented` = a number not in the fact.
Spelled-out numbers ("drei") are not recognised by the checker.
`gen_data.py` regenerates `sheets.json` and `facts.json`.
