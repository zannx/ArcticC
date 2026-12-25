# ArcticC project challenges

Try a challenge in [Academy](https://arcticc-playground.clean-gecko-7746.chatgpt.site/academy.html#challenges)
or work offline. Read one line of JSON, print one answer and check all cases.
The tasks and tests in this checkout can be [built locally](../playground/README.md#run-locally).

| Project | English | Slovenščina | Extension |
| --- | --- | --- | --- |
| Cycling ascent | [Solve](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?challenge=ascent&lang=en) | [Vzpon s kolesom](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?challenge=ascent&lang=sl) | Find the steepest climb by including segment lengths. |
| Radio silence | [Solve](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?challenge=uptime&lang=en) | [Radijska tišina](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?challenge=uptime&lang=sl) | Produce a timeline of outages. |
| Off-grid battery | [Solve](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?challenge=battery&lang=en) | [Baterija v koči](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?challenge=battery&lang=sl) | Use the [SDK](sdk.md) to chart the battery level. |

## Team contest

[Download the bilingual contest kit](https://arcticc-playground.clean-gecko-7746.chatgpt.site/contest-kit.zip)
to host a 60-minute session with the three tasks above. Only the organizer
needs the scoring tool. Install Python 3.10+ and use ArcticC CLI 1.2.0 or
later on team computers. No network or account is needed after setup.

1. Extract the archive. From the folder with `score.py` run
   `python score.py prepare 42`. Pick a new round number each session.
   Give each pair a number, a copy of `teams/en` or `teams/sl` and the license.
2. Allow 40 minutes to write and test the three programs. Hand out
   `round-42.json` for the final run. Team 7 saves it beside `play.py`,
   runs `python play.py round-42.json 7` there and submits `team-7.json` only.
3. Save the anonymous JSON files in an empty `entries` folder. Run
   `python score.py rank 42 entries` with the original kit. The scorer
   checks four answers per task, one point each. Ties share a rank.
   Never run someone else's code on the organizer computer.

This is supervised practice. Scores measure answers. Ask pairs to explain
their approach in person. See `README-en.md` in the ZIP for timing and rules.

## Keep your work

Use **Check** for the supplied cases. Save edits using the download button before
you leave the editor. **Get GitHub project** downloads a clean starter ZIP.
Extract it, replace its `main.arcticc` with your own file and run the checks
in that directory with Python 3.10+ and [CLI 1.2.0](https://github.com/zannx/ArcticC/releases/tag/v1.2.0).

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

## Tekmovanje v parih

[Prenesi dvojezični tekmovalni paket](https://arcticc-playground.clean-gecko-7746.chatgpt.site/contest-kit.zip)
za 60-minutno tekmovanje s tremi zgornjimi izzivi. Pripravi Python 3.10 ali
novejši, na računalnikih parov tudi ArcticC CLI 1.2.0 ali novejši. Tekmovanje
lahko v celoti poteka brez povezave.

1. Razširi arhiv. V mapi s skripto `score.py` zaženi `python score.py prepare 42`.
   Vsakič uporabi drugo številko kroga. Vsakemu paru dodeli številko ter
   kopijo mape `teams/sl` ali `teams/en` in licenco.
2. Po 40 minutah programiranja in preverjanja razdeli `round-42.json`.
   Par s številko 7 jo shrani poleg `play.py` in v isti mapi zažene
   `python play.py round-42.json 7`. Odda le `team-7.json`.
3. Anonimne datoteke JSON shrani v prazno mapo `entries`. V izvirnem
   paketu zaženi `python score.py rank 42 entries`. Pri vsaki nalogi štejejo
   štirje odgovori, vsak je vreden eno točko. Ob izenačenju si pari delijo
   mesto. Na računalniku organizatorja nikoli ne zaganjaj kode tekmovalcev.

Vadba poteka pod nadzorom. Točke merijo pravilnost odgovorov. Pari naj svojo
rešitev tudi razložijo. Potek in pravila so v datoteki `README-sl.md` v paketu.

## Izzivi v slovenščini

Izberi izziv in uporabi **Preveri**. Pred odhodom iz urejevalnika shrani
datoteko s svojo rešitvijo. Gumb **Prenesi projekt za GitHub** prenese začetni
projekt z navodili. V razširjeni mapi zamenjaj `main.arcticc` s svojo rešitvijo
in zaženi `python check.py`. V `cases.json` dodaj še svoj preizkus.
V opisu utemelji rešitev in preizkus. Če želiš objaviti samostojno razširitev,
ohrani licenco in mapo `.github`, nato preveri zagon v zavihku Actions.
Šolske naloge lahko ostanejo zasebne. Glej tudi [gradiva za pouk](education.md).
