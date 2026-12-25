# ArcticC project challenges

Try a challenge in [Academy](https://arcticc-playground.clean-gecko-7746.chatgpt.site/academy.html#challenges)
or work offline. Read one line of JSON, print one answer and check all cases.
The tasks and tests in this checkout can be [built locally](../playground/README.md#run-locally).

| Project | English | Slovenščina | Extension |
| --- | --- | --- | --- |
| Cycling ascent | [Solve](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?challenge=ascent&lang=en) | [Vzpon s kolesom](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?challenge=ascent&lang=sl) | Find the steepest climb by including segment lengths. |
| Radio silence | [Solve](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?challenge=uptime&lang=en) | [Radijska tišina](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?challenge=uptime&lang=sl) | Produce a timeline of outages. |
| Off-grid battery | [Solve](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?challenge=battery&lang=en) | [Baterija v koči](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?challenge=battery&lang=sl) | Use the [SDK](sdk.md) to chart the battery level. |

## Keep your work

Use **Check** for the supplied cases. Save edits using the download button before
you leave the editor. **Get GitHub project** downloads a clean starter ZIP.
Extract it, replace its `main.arcticc` with your own file and run the checks
in that directory with Python 3.10+ and [CLI 1.1.0](https://github.com/zannx/ArcticC/releases/tag/v1.1.0).

~~~sh
python check.py
~~~

Add a new input and expected output to `cases.json`. Explain the boundary it
tests, how the program works and the cost of processing a long input.

## Share an original project

For an optional public project, keep the MIT notice for the starter. Review
your code, example data and licensing. Create a repository for your own work
and include the hidden `.github` folder. Its workflow installs the pinned CLI,
verifies the package checksum and runs your checks on pushes and pull requests.
Do not include credentials or student records.

Once the project has its own purpose and tests, follow the
[review guide](../community/SHOWCASE.md). Submission and acceptance are separate.
A project can stay private for class. Participation never requires creating
public repositories to increase file counts.

## Izzivi v slovenščini

Izberi izziv in uporabi **Preveri**. Pred odhodom iz urejevalnika shrani
datoteko s svojo rešitvijo. Gumb **Prenesi projekt za GitHub** prenese začetni
projekt z navodili. V razširjeni mapi zamenjaj `main.arcticc` s svojo rešitvijo
in zaženi `python check.py`. V `cases.json` dodaj še svoj preizkus.
V opisu utemelji rešitev in preizkus. Če želiš objaviti samostojno razširitev,
ohrani licenco in mapo `.github`, nato preveri zagon v zavihku Actions.
Šolske naloge lahko ostanejo zasebne. Glej tudi [gradiva za pouk](education.md).
