# ArcticC worksheet · Measurements in order

Work in pairs. Choose section A or B. In each project folder, read `README.md`,
change `main.arcticc` and run `python check.py`. The program receives one JSON
array on one line. Print only the requested result. If your system uses
`python3`, substitute it for `python`. Keep all original cases.

## A · Cycling ascent · 45 minutes

Open `students/ascent-en`. A bike computer stores the altitude in metres at
each checkpoint. Print total ascent and descent as positive distances or zero, separated by a slash.
A route with fewer than two measurements gives `0/0`. First fill the table for `[10,16,12,12,17]`.

| Height | Previous height | Gain on segment | Total gain | Total descent |
| --- | --- | --- | --- | --- |
| 10 | — | — | 0 | 0 |
| 16 | ______ | ______ | ______ | ______ |
| 12 | ______ | ______ | ______ | ______ |
| 12 | ______ | ______ | ______ | ______ |
| 17 | ______ | ______ | ______ | ______ |

1. How far above the start is the last checkpoint? ______ m. How much climbing did you do? ______ m.
2. Which height must the program remember after the descent? Why? ____________________
3. Replace the starter's length calculation. Check all six cases. Record your score ____ / 6.
4. Predict the result for `[6,1,6]`. ______. Add a different route to `cases.json`
   as an object like `{"input":"[1,3]","output":"2/0"}`. Separate objects with a comma.

**Extension** — On a copy, find the biggest gain between adjacent checkpoints.
For the table above, the biggest gain is ______ m. How would a flat route behave?

---

## B · Monitoring a remote station · 90 minutes

### Radio silence

In `students/uptime-en`, each number counts packets in one minute. Print
`start/length` for the earliest longest sequence of zeros. Minutes start at 1.
With no silence print `0/0`. Trace `[0,0,4,0,0]` before coding.

| Minute | 1 | 2 | 3 | 4 | 5 |
| --- | --- | --- | --- | --- | --- |
| Current run | ____ | ____ | ____ | ____ | ____ |
| Best start | ____ | ____ | ____ | ____ | ____ |
| Best length | ____ | ____ | ____ | ____ | ____ |

Why would updating the record on an equal length be wrong? ____________________
Add a test for a run ending in the last minute. Result ____ / 7.

### Off-grid battery

In `students/battery-en`, each number is an hourly energy change in Wh.
Store every surplus. Find the smallest starting charge that keeps the level
non-negative, then the smallest capacity it requires. Print `charge/capacity`.
For an empty input print `0/0`.

| Hour | 0 | 1 | 2 | 3 | 4 |
| --- | --- | --- | --- | --- | --- |
| Change | — | +3 | −5 | +4 | −3 |
| Total starting at zero | 0 | ____ | ____ | ____ | ____ |
| Level with minimum charge | ____ | ____ | ____ | ____ | ____ |

1. Which hour proves that a smaller charge fails? ______. Which sets capacity? ______.
2. Describe what each variable means after k readings. How does memory use change as k grows? ____________________
3. Add a boundary case. Explain your prediction before checking. Result ____ / 7.

**Extension** — Could the same sequence fit a 4 Wh battery if you chose a
different initial charge? Justify your answer. ____________________
