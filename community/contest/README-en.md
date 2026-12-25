# ArcticC field station · Organize a 60-minute round

Host an offline practice competition. Each pair writes three ArcticC programs
to process route, packet and battery measurements. Use anonymous team numbers
from 1 to 999. Everyone gets the same inputs and time. No account is needed.

## Before the session

Install Python 3.10+ on the organizer computer. On team computers install
Python 3.10+, .NET 10 and ArcticC CLI 1.2.0 or later. Try the practice round
below first. Use `python3` in place of `python` if needed.

1. Extract the ZIP. In the folder with `score.py`, run `python score.py prepare 42`.
   The result is `round-42.json`. Choose a fresh number between 1 and 999999
   for each session. The same number and kit version reproduce the inputs.
2. Give each pair its own copy of `teams/en` or `teams/sl` and the MIT license.
   Their README includes instructions. Keep the scoring script with you.
3. Create an empty folder called `entries` on your computer, outside the
   folder containing the team scripts. Accept only the JSON file for the assigned
   number. Store it under that number yourself. Keep Python files and unrelated
   data out of this folder.

## Schedule

| Minutes | Activity |
| --- | --- |
| 0–5 | Assign numbers, confirm the language and check the tools. |
| 5–45 | Pairs solve three tasks in any order. They swap keyboard roles midway. |
| 45–55 | Hand out the round JSON. Each pair runs its own code and submits one answer file. |
| 55–60 | Rank the answers. Ask a pair to explain how they handled equal runs of silence. |

## Score

Run `python score.py rank 42 entries` with your chosen number. Every correct
answer is worth one point. Four cases per task give 12 points. Missing
answers (`null`) and wrong answers score zero. Equal totals share a rank,
for example 1, 1, 3. Within a tie the lower team number appears first.
A malformed entry or mismatched round stops scoring so you can request a
corrected file. Accept one final file per team.

Use the original kit to score. It reads JSON only. Never run a team's
scripts or source on the organizer computer. This is a supervised practice
activity. The score measures answers only and cannot establish authorship.
Review a team's explanation in person. Keep results local and discard entries
after the discussion.
