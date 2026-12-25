# Relay Cup · Round 150

[Play in English](https://arcticc-playground.clean-gecko-7746.chatgpt.site/cup.html?lang=en)
or [igraj v slovenščini](https://arcticc-playground.clean-gecko-7746.chatgpt.site/cup.html?lang=sl).
Solve three measurement problems in ArcticC. Each has four cases. Every
correct answer earns one point, for a maximum of **12 points**. You can
practice without a GitHub account or enter the public ranking.

## Rules

Use the same [round 150 inputs](https://arcticc-playground.clean-gecko-7746.chatgpt.site/round-150.json)
for every attempt. Each program reads one JSON array and prints two
non-negative integers separated by a slash, without spaces or a newline.
Use ordinary decimal digits without leading zeros.

| Task | Required output | Worked example |
| --- | --- | --- |
| Cycling ascent · `ascent` | Add all uphill changes, then all downhill distances. | `[5,8,2,4]` gives `5/6`. |
| Radio silence · `uptime` | Find the first minute and length of the longest run of zeros. Count from one and keep the first run in a tie. | `[1,0,0,1,0]` gives `2/2`. |
| Off-grid battery · `battery` | Find the least starting charge that keeps every balance non-negative, then the smallest capacity for that starting charge. | `[-2,5,-1]` gives `2/5`. |

For a route with fewer than two points, no radio silence or an empty battery
log, print `0/0`. Incorrect or missing answers score zero. Equal totals share
a rank. If two teams come first, the next is third. The lower GitHub issue
number appears first within a tie. There is no speed bonus.

## Play offline

Download the [contest kit](https://arcticc-playground.clean-gecko-7746.chatgpt.site/contest-kit.zip).
Use Python 3.10+ and ArcticC CLI 1.2.0 or later. These steps also work
for a private practice run.

1. Extract the kit. From the directory containing `score.py`, run
   `python score.py prepare 150`. It generates the same `round-150.json`
   used on the Cup page. Copy that file beside `play.py` in `teams/en`
   or `teams/sl`.
2. Edit the three `main.arcticc` files in your team directory. Run
   `python check.py` inside each task folder to check the practice cases.
3. From beside `play.py`, run `python play.py round-150.json 7`. The number
   7 is a local file identifier only. The tool runs your programs and writes
   `team-7.json`. Move the file aside before repeating the run.
4. To check a score offline, copy the file to an empty `entries` directory
   beside `score.py` and run `python score.py rank 150 entries` there.

For a supervised classroom event with anonymous local results, see the
[offline team contest](challenges.md#team-contest). Keep student submissions
private.

## Submit for review

Use the [Relay Cup issue form](https://github.com/zannx/ArcticC/issues/new?template=relay-cup.yml)
only if you want your result published. Your GitHub account, answers and
explanation will be public. The reviewed data and downloadable source include
your alias, issue number and answers. The ranking lists your alias, points
and a link back to the issue. Avoid personal details, school names and secrets.

1. Choose a unique team alias with 3–24 ASCII letters, digits, hyphens or
   underscores. Start with a letter. Case alone does not distinguish teams.
2. Paste the complete answer JSON from the browser or `team-7.json`.
   No attachments or programs are needed. Use exactly the fields below.
   Replace each `null` with that case's answer, for example `"2/5"`, or
   leave it empty as `null`. Keep the original order of the four cases.

~~~json
{
  "round": 150,
  "answers": {
    "ascent": [null, null, null, null],
    "uptime": [null, null, null, null],
    "battery": [null, null, null, null]
  }
}
~~~

3. Explain one algorithm and a boundary case in English or Slovenian.
   Confirm that the answers are yours and that you agree to publication.
   Submit one final entry per team. If you need a correction, reply on
   the same issue.

A maintainer reviews the issue and recalculates the result before including
it in the [public standings](https://arcticc-playground.clean-gecko-7746.chatgpt.site/relay-cup.json).
There are no automatic uploads. The inputs and scorer are public, so a score
measures answer accuracy and cannot establish authorship.

## Pravila in oddaja

V [krogu 150](https://arcticc-playground.clean-gecko-7746.chatgpt.site/cup.html?lang=sl)
reši tri naloge. Pri vzponu izpiši skupni vzpon in spust. Pri radijski
tišini poišči začetek in dolžino najdaljšega zaporedja ničel. Štej od ena,
ob izenačenju izberi prvo zaporedje. Pri bateriji izračunaj najmanjšo začetno
zalogo in potrebno kapaciteto. Števili loči s poševnico. Vsaka naloga ima
štiri primere. Za vsak pravilen odgovor dobiš točko, skupaj največ 12.
Izenačene ekipe si delijo mesto.

Za vajo brez povezave razširi [tekmovalni paket](https://arcticc-playground.clean-gecko-7746.chatgpt.site/contest-kit.zip).
Z ukazom `python score.py prepare 150` pripravi krog. Datoteko
`round-150.json` kopiraj v `teams/sl`. Tam reši naloge in zaženi
`python play.py round-150.json 7`. Rezultat je v datoteki `team-7.json`.

[Prijava na GitHubu](https://github.com/zannx/ArcticC/issues/new?template=relay-cup.yml)
je prostovoljna in javna. Izberi vzdevek s 3 do 24 črkami brez šumnikov,
števkami, vezaji ali podčrtaji. Začni s črko. Prilepi celoten JSON z odgovori,
opiši en postopek in robni primer ter potrdi soglasje za objavo. Oddaj le
eno prijavo na ekipo. Za popravek odgovori v isti prijavi. Ne prilagaj
osebnih podatkov ali programske kode. Vzdrževalec pred objavo na lestvici
pregleda prijavo in ponovno izračuna točke.

## Maintainer review

Use Python 3.10+ from the repository root. Check the original issue in
`zannx/ArcticC`, consent to publication, alias, explanation and duplicate
entries manually. The local tool does not contact GitHub. Save only the
answer JSON as a plain UTF-8 file up to 4096 bytes outside the checkout.
Never run a submitted program, follow an attachment or paste arbitrary issue
text into a shell.

Replace `ANSWERS.json`, `TEAM_ALIAS` and `ISSUE_NUMBER` with the local
filename, validated alias and positive issue number. First preview the
recomputed rank.

~~~sh
python -B community/contest/relay_cup.py check
python -B community/contest/relay_cup.py preview ANSWERS.json --team TEAM_ALIAS --issue ISSUE_NUMBER
~~~

After approval, add the reviewed answers locally. Choose a fresh output
directory for each build.

~~~sh
python -B community/contest/relay_cup.py add ANSWERS.json --team TEAM_ALIAS --issue ISSUE_NUMBER
python -B community/contest/relay_cup.py check
python -B community/contest/relay_cup.py build artifacts/relay-preview
python -B -m unittest discover -s community -p "test_relay_cup.py"
~~~

Review the change to the [roster](../community/contest/relay-cup.json)
in a pull request. Each entry contains only `team`, `issue` and `answers`.
For a correction, review the same issue and edit its existing entry before
running `check`. The tool rejects duplicate aliases or issue numbers,
unrecognized fields, bad answers and more than 999 entries. A valid empty
roster generates an empty leaderboard. Each site build runs the
[offline scorer](../community/contest/score.py) over the recorded answers,
generating `round-150.json` and `relay-cup.json`. Publication requires a
reviewed merge and a site deployment.
