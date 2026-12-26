# ArcticC instructor notes

Choose the 45-minute lesson, the 90-minute lab or the 60-minute project.
Each uses a single pass through a list. Students should already know variables, comparisons and loops.

## Before class

- Install the latest ArcticC CLI, .NET 10 and Python 3.10+ before going offline.
  Check `arcticc --version` and `python --version`. Use `python3` if needed.
- Extract the kit. From each assigned `solutions/<task>-en` folder, run
  `python check.py`. Expect `6/6`. Run the same command in the corresponding
  `students/` folder. The starter passes the strict check but fails some cases.
- Give each pair a writable copy of the assigned student folders, the worksheet
  and the license. Keep `solutions/` for the debrief. Print section A, B or C.
  No accounts, GitHub repository or network connection are required.
- If the CLI is outside PATH, run `python check.py --arcticc "/path/to/arcticc"`.
  A syntax error stops the checker before any examples run. Extra output also
  fails the check. For a paper-only session, trace each input and exchange
  predictions between pairs.

## A · High school · Cycling ascent · 45 minutes

**Outcome** — Distinguish total ascent from net height change. Assign
`students/ascent-en`. Optional Academy preparation uses Weather station
(`snow`) and Trail planner (`ascent`). This challenge also accepts an empty list.

| Minutes | Classroom activity |
| --- | --- |
| 0–5 | Sketch a route with a descent. Ask whether two routes with the same endpoints can have different climbs. |
| 5–12 | Trace worksheet A. Ask which measurement becomes the new baseline after a descent. |
| 12–27 | One partner types, the other explains the running total. Swap after the first check. |
| 27–37 | Run all six cases. Add one example that would catch a missed baseline update. |
| 37–45 | Compare solutions. Each learner explains the first reading and the empty route. |

**Key** — For `[10,16,12,12,17]` the gains are 6, 0, 0 and 5.
The 4 m descent gives output `11/4` and a net change of 7 m. The first reading sets the
baseline. At each step store the current height, even after losing altitude.
The return trip `[6,1,6]` gives `5/5`. For the extension, the largest gain
between adjacent readings in the table is 6 m. A flat route gives 0 m.

## B · University · Monitoring a remote station · 90 minutes

**Outcome** — Design a one-pass algorithm, justify an invariant and test a
boundary case. Assign `students/uptime-en` and `students/battery-en`.
Optional preparation uses Sensor network (`streak`) and Weather station (`minimum`).

| Minutes | Lab activity |
| --- | --- |
| 0–10 | Compare the longest run with the total number of zeros. Agree on minute numbering. |
| 10–30 | Solve Radio silence in pairs. Ask for the shortest input that exposes a tie error. |
| 30–40 | Exchange a new test with another pair. Explain why a run at the end counts. |
| 40–53 | Trace the energy changes. Draw a horizontal zero line and shift the whole graph. |
| 53–73 | Implement Off-grid battery. Test an entirely positive or negative sequence. |
| 73–85 | Prove minimality, estimate time and space and try the extension. |
| 85–90 | Collect the trace, test and explanation locally. |

**Key** — `[0,0,4,0,0]` gives `1/2`. Update the record only on a strictly
longer run. Its start is the current minute minus the run length plus one.
For `[3,-5,4,-3]`, the prefix totals including time zero are 0, 3, −2, 2, −1.
Adding 2 shifts the minimum to zero. Any smaller charge fails at hour 2.
The shifted maximum is 5, so the capacity must be at least 5 Wh. The output is
`2/5`. A 4 Wh limit cannot work. Each scan uses O(n) time and O(1) extra
state beyond the parsed input.

## C · Paired project · Solar relay · 60 minutes

**Outcome** — Connect a limited energy store to a radio. Predict when two
implementations with different update orders will disagree. Assign
`students/relay-en`. Use the same rubric below. Learners can repeat this
project after B, but no previous worksheet is required.

| Minutes | Activity |
| --- | --- |
| 0–10 | Draw a 6 Wh battery with two full cells. Trace the table before coding. |
| 10–20 | In pairs explain what happens when collection reaches exactly 3 Wh or exceeds 6 Wh. |
| 20–40 | Implement the loop. One learner traces energy, the other counts packets and silence. Switch roles after running the checks. |
| 40–53 | Exchange a test with another pair. Look for an input that exposes a wrong update order. |
| 53–60 | Explain the effect of overflow and predict the result with a different capacity. |

**Key** — For `[0,1,7,0,2,0,1]`, the charge after clamping is
2, 3, 6, 3, 2, 2, 3 Wh. After transmission it is 2, 0, 3, 0, 2, 2, 0 Wh.
Minutes 2, 3, 4 and 7 carry a packet. Silence peaks at minutes 5–6, so
the output is `4/2`. For `[1]`, sending before charging gives `0/1`
instead of `1/0`. The input `[10,0,0]` gives `2/1` with 6 Wh capacity
and `3/0` with 9 Wh capacity. After each minute the remaining charge is
between 0 and 3 Wh for the original battery. A single pass costs O(n)
time and O(1) extra space apart from the input.

## Assessment · 10 points per lesson

| Evidence | Points |
| --- | --- |
| Correct trace and units or indexing | 2 |
| Six original cases per assigned task, with general code | 4 |
| New boundary case with a justified expected value | 2 |
| Explanation of the baseline, invariant with complexity, or update order | 2 |

For the two-task lab split the four implementation points evenly.
After a pilot, record the duration, common obstacle and one suggested change.
Report only anonymous group totals if choosing to share feedback.
